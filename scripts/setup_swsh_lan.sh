#!/usr/bin/env bash
# 剑盾局域网交换（swsh-lan）一键部署 / 重装脚本
#
# 幂等：可以反复执行，不会重复建目录、不会丢数据、不会重复起容器。
# 换系统 / 换机器 / 换 IP / 换网段后，只需要重跑这一个脚本。
#
# 用法：
#   bash scripts/setup_swsh_lan.sh              # 构建（有缓存）+ 拉起 + 健康检查
#   bash scripts/setup_swsh_lan.sh --rebuild    # 强制无缓存重建镜像
#   bash scripts/setup_swsh_lan.sh --check      # 只做健康检查，不改动任何东西
#   bash scripts/setup_swsh_lan.sh --no-build   # 用现有镜像直接拉起
#
# 可用环境变量覆盖（默认值与 docker-compose.yml 保持一致）：
#   PKHEX_DATA_DIR      宿主机数据目录，默认 /opt/docker/pkhex-alm/data
#   PKHEX_EXPORT_DIR    宿主机导出目录，默认 /opt/docker/pkhex-alm/exports
#   SWSH_SERVICE_PORT   交换服务控制端口，默认 8099
#   WEB_PORT            网页端口，默认 8080（被占用时自动换）
set -euo pipefail

REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_DIR"

DATA_DIR="${PKHEX_DATA_DIR:-/opt/docker/pkhex-alm/data}"
EXPORT_DIR="${PKHEX_EXPORT_DIR:-/opt/docker/pkhex-alm/exports}"
RECEIVED_DIR="$EXPORT_DIR/received"
SWSH_PORT="${SWSH_SERVICE_PORT:-8099}"
WEB_PORT="${WEB_PORT:-8080}"


MODE="normal"
case "${1:-}" in
  --rebuild)  MODE="rebuild" ;;
  --no-build) MODE="nobuild" ;;
  --check)    MODE="check" ;;
  -h|--help)  sed -n '2,20p' "$0"; exit 0 ;;
  "") ;;
  *) echo "未知参数：$1（可用：--rebuild / --no-build / --check）" >&2; exit 2 ;;
esac

say()  { printf '\n\033[1;36m==> %s\033[0m\n' "$*"; }
ok()   { printf '    \033[32m✓\033[0m %s\n' "$*"; }
warn() { printf '    \033[33m!\033[0m %s\n' "$*"; }
die()  { printf '\n\033[31m✗ %s\033[0m\n' "$*" >&2; exit 1; }

# ---------- 0. 前置检查 ----------
say "环境检查"
command -v docker >/dev/null 2>&1 || die "没有找到 docker，请先安装 Docker Engine"
docker info >/dev/null 2>&1 || die "当前用户无法访问 Docker（试试 sudo，或把用户加入 docker 组）"
if docker compose version >/dev/null 2>&1; then
  DC=(docker compose)
elif command -v docker-compose >/dev/null 2>&1; then
  DC=(docker-compose)
else
  die "没有 docker compose 插件，请安装 docker-compose-plugin"
fi
ok "docker $(docker version --format '{{.Server.Version}}' 2>/dev/null || echo '?')，compose 可用：${DC[*]}"

# compose 项目名固定，换机后容器归属稳定
COMPOSE_PROJECT="pkhex-alm-collector"
export COMPOSE_PROJECT_NAME="$COMPOSE_PROJECT"

# ---------- 1. 目录（幂等创建） ----------
if [ "$MODE" != "check" ]; then
  say "准备数据目录"
  mkdir -p "$DATA_DIR" "$EXPORT_DIR" "$RECEIVED_DIR"
  ok "数据目录 $DATA_DIR"
  ok "导出目录 $EXPORT_DIR（收到的精灵落在 received/）"
fi

# ---------- 2. 构建镜像 ----------
if [ "$MODE" = "normal" ] || [ "$MODE" = "rebuild" ]; then
  say "构建镜像"
  BUILD_ARGS=(build)
  [ "$MODE" = "rebuild" ] && BUILD_ARGS+=(--no-cache)
  "${DC[@]}" "${BUILD_ARGS[@]}" pkhex-web swsh-lan \
    || die "镜像构建失败，请查看上方输出"
  ok "pkhex-alm-collector:dev 与 swsh-lan:latest 已就绪"
fi

# ---------- 3. 拉起服务 ----------
if [ "$MODE" != "check" ]; then
  say "启动服务（compose 统一编排）"

  # 历史遗留：容器可能是早期手工 docker run 建的，或属于另一个 compose 项目。
  # compose 按名字接管不了，这里先识别并清掉（数据都在宿主目录，不丢）。
  adopt_or_remove() {
    local name="$1" project
    docker inspect "$name" >/dev/null 2>&1 || return 0
    project=$(docker inspect "$name" --format '{{index .Config.Labels "com.docker.compose.project"}}' 2>/dev/null || true)
    if [ -n "$project" ] && [ "$project" != "$COMPOSE_PROJECT" ]; then
      warn "容器 $name 属于旧 compose 项目「$project」，移除以便接管"
      "${DC[@]}" -p "$project" rm -sf "$name" >/dev/null 2>&1 || docker rm -f "$name" >/dev/null 2>&1 || true
    elif [ -z "$project" ]; then
      warn "容器 $name 是手工创建的（不属于任何 compose 项目），移除以便接管"
      docker rm -f "$name" >/dev/null 2>&1 || true
    fi
  }
  adopt_or_remove pkhex-alm
  adopt_or_remove swsh-lan

  # host 网络下端口直接绑在宿主机上。若 WEB_PORT 已被别的服务占用（例如 webdav
  # 占了 127.0.0.1:8080），自动换一个空闲端口，不用手工排查。
  # 注意：正在运行的 pkhex-alm 自己占着的端口不算冲突，优先复用，避免每次换端口。
  port_free() { ! ss -tln 2>/dev/null | grep -qE "[:.]$1[[:space:]]"; }
  own_web_port() {
    # 从运行中容器的 ASPNETCORE_URLS 里读出端口
    docker inspect pkhex-alm --format '{{range .Config.Env}}{{println .}}{{end}}' 2>/dev/null \
      | sed -n 's|^ASPNETCORE_URLS=.*:\([0-9]\+\)$|\1|p' | head -1
  }
  current_web_port=$(own_web_port)
  if [ -n "$current_web_port" ] && [ "$current_web_port" != "$WEB_PORT" ]; then
    WEB_PORT="$current_web_port"
    ok "沿用已运行容器的端口 $WEB_PORT"
  elif ! port_free "$WEB_PORT"; then
    orig_port="$WEB_PORT"
    for p in 8080 8088 8090 9090 9080; do
      if port_free "$p"; then WEB_PORT="$p"; break; fi
    done
    if [ "$WEB_PORT" = "$orig_port" ]; then
      die "宿主机端口都被占用，请用 WEB_PORT=xxxx 指定一个空闲端口"
    fi
    warn "端口 $orig_port 已被占用，自动改用 $WEB_PORT"
  fi

  # 监听地址：host 网络下直接绑 0.0.0.0 + 自动挑选的空闲端口。
  # 不能继续用 8080，因为宿主机 127.0.0.1:8080 可能已被别的服务（如 webdav）占用。
  WEB_LISTEN="http://0.0.0.0:$WEB_PORT"

  # 导出 / 数据目录通过环境变量传给 compose，避免写死路径
  PKHEX_DATA_DIR="$DATA_DIR" PKHEX_EXPORT_DIR="$EXPORT_DIR" \
    SWSH_SERVICE_PORT="$SWSH_PORT" WEB_PORT="$WEB_PORT" \
    WEB_LISTEN="$WEB_LISTEN" \
    "${DC[@]}" up -d pkhex-web swsh-lan \
    || die "compose 启动失败，请查看上方输出"
  ok "容器已交给 compose 管理（重启策略 unless-stopped，开机自启）"
fi

# 健康检查用这个地址探测网页端。
# host 网络下服务直接监听宿主端口，回环即可；
# --check 模式下没经过启动流程，若 8080 被别的服务占着就按顺序找一个能响应的。
WEB_PROBE_HOST="127.0.0.1"
web_responds() {
  # 回环或局域网 IP 任一个能响应即可（8080 可能只绑了局域网 IP）
  curl -fsS -m 2 "http://127.0.0.1:$1/api/health" 2>/dev/null | grep -q '"vaultCount"\|"status"' && return 0
  local lip
  lip=$(ip -4 -o addr show 2>/dev/null \
    | awk '$2!="lo" && $4 ~ /^(192\.168\.|10\.|172\.(1[6-9]|2[0-9]|3[01])\.)/ {print $4}' \
    | cut -d/ -f1 | head -1)
  [ -n "$lip" ] || return 1
  curl -fsS -m 2 "http://$lip:$1/api/health" 2>/dev/null | grep -q '"vaultCount"\|"status"' || return 1
  WEB_PROBE_HOST="$lip"
  return 0
}
if ! web_responds "$WEB_PORT"; then
  for p in 8080 8088 8090 9090 9080; do
    if web_responds "$p"; then WEB_PORT="$p"; break; fi
  done
fi

# ---------- 4. 健康检查 ----------
say "健康检查（最多等 60 秒）"
health_ok=0
for i in $(seq 1 30); do
  # 网页端 /api/health 只证明 pkhex-web 活着；
  # 交换服务与它共用网络命名空间，所以由 swsh-lan 自己探回环 :8099
  if curl -fsS -m 3 "http://$WEB_PROBE_HOST:$WEB_PORT/api/health" >/dev/null 2>&1 \
     && docker exec swsh-lan python3 -c "import urllib.request; urllib.request.urlopen('http://127.0.0.1:$SWSH_PORT/health', timeout=3).read()" >/dev/null 2>&1; then
    health_ok=1
    break
  fi
  sleep 2
done
[ "$health_ok" = "1" ] || {
  printf '\n--- pkhex-alm 最近日志 ---\n'
  docker logs --tail 20 pkhex-alm >&2 2>&1 || true
  printf '\n--- swsh-lan 最近日志 ---\n'
  docker logs --tail 20 swsh-lan >&2 2>&1 || true
  die "健康检查超时：网页 :$WEB_PORT 或交换服务 :$SWSH_PORT 未就绪"
}
ok "网页服务 :$WEB_PORT 正常（$WEB_PROBE_HOST）"
ok "交换服务 :$SWSH_PORT 正常"

# 网页端能真正连到交换服务吗（这是最容易踩的坑）
probe=$(curl -fsS -m 8 "http://$WEB_PROBE_HOST:$WEB_PORT/api/swsh/status" 2>/dev/null || echo '')
if printf '%s' "$probe" | grep -q '"available":true'; then
  ok "网页 → 交换服务连通（available=true）"
else
  warn "网页连不上交换服务：$probe"
  warn "常见原因：swsh-lan 没有和 pkhex-web 共用网络命名空间。请确认用的是 docker compose 而不是手动 docker run。"
fi

# 自动探测到的局域网 IP
netinfo=$(curl -fsS -m 8 "http://$WEB_PROBE_HOST:$WEB_PORT/api/swsh/netinfo?refresh=true" 2>/dev/null || echo '')
# 顶层 "ip" 字段（candidates 里也有 "ip"，必须只取第一个）
ip=$(printf '%s' "$netinfo" | grep -o '"ip":"[^"]*"' | head -1 | cut -d'"' -f4)
if [ -n "$ip" ]; then
  ok "自动探测到本机局域网 IP：$ip（留空即用这个）"
else
  warn "没探测到私有局域网 IP，请确认已连上路由器；也可在网页里手动填写"
fi

say "完成"
cat <<EOF
    网页入口：  http://$ip:$WEB_PORT    （或 http://$(hostname -I 2>/dev/null | awk '{print $1}'):$WEB_PORT）
    交换服务：  http://127.0.0.1:$SWSH_PORT/health
    重启后自动恢复：容器带 unless-stopped，开机即起

    下一步（在网页里）：
      1) 「Showdown 纯文本 / 整队批量导入」生成整队 → 点「📤 生成并发送到第 4 栏」
      2) 第 4 栏 IP 留空 → 点「▶ 启动交换服务」
      3) 日志出现 "[lan] session ... waiting for a console" 即就绪
      4) Switch 游戏内 L + R + 左摇杆 切局域网模式 → 通信 → 交换

    排查命令：
      docker compose ps
      docker logs -f swsh-lan
      bash scripts/setup_swsh_lan.sh --check
EOF
