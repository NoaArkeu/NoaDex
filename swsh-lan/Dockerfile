# 剑盾局域网模式（LAN Mode）本地交换服务
#
# 与 lan-play/ 的区别：
#   lan-play  -> 通过公网中继服务器跨网络联机（远程联机）
#   swsh-lan  -> 与 Switch 在同一个 Wi-Fi 下，用游戏自带的 LAN Mode 直连交换（本机导入）
#
# 不需要破解 Switch，不需要 sys-botbase，不需要 prod.keys，不需要中继服务器。
FROM ubuntu:24.04

ENV DEBIAN_FRONTEND=noninteractive \
    PYTHONUNBUFFERED=1 \
    PYTHONPATH=/app/vendor/LDN:/app \
    POKELDN_DATA=/app/data

RUN apt-get update && apt-get install -y --no-install-recommends \
        python3 \
        python3-pip \
        python3-venv \
        libpcap0.8 \
        ca-certificates \
        iproute2 \
        net-tools \
        tzdata \
    && rm -rf /var/lib/apt/lists/*

# Ubuntu 24.04 的 pip 受 PEP 668 保护，用独立 venv 隔离
RUN python3 -m venv /opt/venv \
    && /opt/venv/bin/pip install --no-cache-dir --upgrade pip

WORKDIR /app

# 先只装依赖，改业务代码时可复用这一层缓存。
# requirements.txt 里 -e ./vendor/LDN 是本地包，必须先 COPY 进来。
COPY requirements.txt /app/requirements.txt
COPY vendor /app/vendor
RUN /opt/venv/bin/pip install --no-cache-dir -r /app/requirements.txt

COPY pokeldn /app/pokeldn
COPY bin /app/bin
COPY config /app/config
COPY lan_service.py /app/lan_service.py

ENV PATH=/opt/venv/bin:$PATH

RUN mkdir -p /app/data /app/exports

EXPOSE 8099

CMD ["python3", "/app/lan_service.py"]
