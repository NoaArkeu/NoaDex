# 1.1.0 发布验证与磁盘占用

正式服务当前PKHeX.Core 26.12.2.0，分组随机种子 `1153088367`，抽测 24 只，通过 24，异常 0。JSON原始结果见 [random-legality-sample.json](random-legality-sample.json)。同种子再次抽测结果相同。

抽测读取现有母版、近期入库和已发布专题文件，不生成或修复宝可梦。旧世代组确保含地球奖章代表；变体组含机制公母和糖饰；原生组含专属格式形态。所有项目同时核对本地合法性和对应索引字段，异常时单列原因短句。

| 分组 | 宝可梦 / 形态 / 性别 | 容器 | 起源 | 闪光 | 球种 | 奖章 / 地球 | 合法性 / 索引 |
|---|---|---|---|---|---|---|---|
| 旧世代母版 | #0038 九尾 / Form00 / 雌 | PK8 | Gen3 CXD | 否 | Luxury | 44 / 有地球 | 通过 / 一致 |
| 旧世代母版 | #0326 噗噗猪 / Form00 / 雌 | PK7 | Gen3 E | 是 | Luxury | 27 | 通过 / 一致 |
| 旧世代母版 | #0703 小碎钻 / Form00 / 无性别 | PK8 | Gen6 OR | 是 | Poke | 36 | 通过 / 一致 |
| 旧世代母版 | #0371 宝贝龙 / Form00 / 雌 | PK8 | Gen3 E | 是 | Luxury | 42 | 通过 / 一致 |
| 新世代母版 | #0869 霜奶仙 / Form02 / 雌 | PK8 | Gen8 SH | 是 | Friend | 5 | 通过 / 一致 |
| 新世代母版 | #0978 米立龙 / Form00 / 雌 | PK9 | Gen9 VL | 是 | Level | 8 | 通过 / 一致 |
| 新世代母版 | #0807 捷拉奥拉 / Form00 / 无性别 | PK8 | Gen8 SW | 是 | Cherish | 6 | 通过 / 一致 |
| 新世代母版 | #0855 怖思壶 / Form01 / 无性别 | PK9 | Gen8 SH | 否 | Cherish | 11 | 通过 / 一致 |
| 近期预构建/入库 | #0876 爱管侍 / Form01 / 雌 | PK8 | Gen8 SH | 是 | Moon | 10 | 通过 / 一致 |
| 近期预构建/入库 | #0890 无极汰那 / Form00 / 无性别 | PK9 | Gen8 SH | 否 | Moon | 10 | 通过 / 一致 |
| 近期预构建/入库 | #0888 苍响 / Form00 / 无性别 | PK9 | Gen8 SW | 否 | Lure | 10 | 通过 / 一致 |
| 近期预构建/入库 | #0895 雷吉铎拉戈 / Form00 / 无性别 | PK9 | Gen8 SH | 否 | Friend | 10 | 通过 / 一致 |
| 地区/公母/糖饰 | #0902 幽尾玄鱼 / Form01 / 雌 | PA8 | Gen9 VL | 是 | Friend | 9 | 通过 / 一致 |
| 地区/公母/糖饰 | #0869 霜奶仙 / Form07 / 雌 | PK9 | Gen8 SH | 是 | Level | 10 | 通过 / 一致 |
| 地区/公母/糖饰 | #0423 海兔兽 / Form01 / 雌 | PK8 | Gen4 Pt | 否 | Luxury | 40 | 通过 / 一致 |
| 地区/公母/糖饰 | #0676 多丽米亚 / Form08 / 雌 | PA9 | Gen6 OR | 是 | Luxury | 28 | 通过 / 一致 |
| 特殊原生格式 | #0025 皮卡丘 / Form03 / 雌 | PK6 | Gen6 AS | 否 | Poke | 15 | 通过 / 一致 |
| 特殊原生格式 | #0201 未知图腾 / Form18 / 无性别 | PA8 | Gen3 LG | 否 | Luxury | 36 | 通过 / 一致 |
| 特殊原生格式 | #0676 多丽米亚 / Form01 / 雌 | PA9 | Gen6 OR | 是 | Luxury | 28 | 通过 / 一致 |
| 特殊原生格式 | #0201 未知图腾 / Form12 / 无性别 | PA8 | Gen3 LG | 是 | Luxury | 36 | 通过 / 一致 |
| 贵重球 | #0493 阿尔宙斯 / Form08 / 无性别 | PK9 | Gen6 AS | 否 | Cherish | 33 | 通过 / 一致 |
| 贵重球 | #1003 古鼎鹿 / Form00 / 无性别 | PK9 | Gen9 SL | 是 | Cherish | 8 | 通过 / 一致 |
| 贵重球 | #0149 快龙 / Form00 / 雄 | PK8 | Gen4 D | 否 | Cherish | 39 | 通过 / 一致 |
| 贵重球 | #0346 摇篮百合 / Form00 / 雄 | PK8 | Gen5 B2 | 否 | Cherish | 33 | 通过 / 一致 |

“一致”指实际文件与记录中的形态、闪光、性别（专题）、起源/奖章（母版）、糖饰及SHA256（专题）等相符；贵重球组还核对实际Ball.Cherish。它不是对最早起源或全局最优评分的穷举证明。性格/PID/闪光关联规则保持原样，局部抽测也不等于全库永远无异常。

## 磁盘占用快照

`du -x -B1` 统计物理分配空间：项目 + data + exports 共 **0.182166 GB**（0.169655 GiB）。GB按10⁹字节计算；目录各层互相包含，不可把总计再与子目录相加。Git提交会增加少量对象空间，以下为提交前快照。机器结果见 [disk-usage-report.json](disk-usage-report.json)。

| 目录 | 实际分配 GB | 用途 |
|---|---:|---|
| `/home/pi/pkhex-alm-collector` | 0.121221 | 代码、前端专题、依赖、工具缓存及Git |
| `/opt/docker/pkhex-alm/data` | 0.055792 | 主母版、构建来源、备份 |
| `/opt/docker/pkhex-alm/exports` | 0.005153 | 生成与接收文件 |

主要子目录（已计入上表）：

| 子目录 | 实际分配 MB |
|---|---:|
| `/home/pi/pkhex-alm-collector/swsh-lan` | 6.959 |
| `/home/pi/pkhex-alm-collector/vault_imports` | 4.579 |
| `/home/pi/pkhex-alm-collector/external` | 5.751 |
| `/home/pi/pkhex-alm-collector/obj` | 0.823 |
| `/home/pi/pkhex-alm-collector/bin` | 22.082 |
| `/home/pi/pkhex-alm-collector/wwwroot` | 31.277 |
| `/home/pi/pkhex-alm-collector/Engine` | 0.172 |
| `/home/pi/pkhex-alm-collector/scripts` | 39.813 |
| `/home/pi/pkhex-alm-collector/.git` | 9.490 |
| `/home/pi/pkhex-alm-collector/docs` | 0.135 |
| `/opt/docker/pkhex-alm/data/master_vault` | 16.605 |
| `/opt/docker/pkhex-alm/data/release-1.1.0-before-20261207-011254` | 0.831 |
| `/opt/docker/pkhex-alm/data/library-build` | 36.422 |
| `/opt/docker/pkhex-alm/data/backend-update-20261207-003506` | 1.917 |
| `/opt/docker/pkhex-alm/exports/received` | 0.025 |

额外占用（不在上述源码/data/exports合计内）：

- Docker日志 `pkhex-alm`：23.548 MB。
- Docker日志 `swsh-lan`：0.012 MB。
- 本轮/前轮测试构建副本 `/tmp/collector-backend-20261207`：0.059965 GB。保留用于复现；未擅自删除。
- 本轮/前轮测试构建副本 `/tmp/collector-backend-tests`：0.056652 GB。保留用于复现；未擅自删除。
- 本轮/前轮测试构建副本 `/tmp/collector-library`：0.059335 GB。保留用于复现；未擅自删除。
- 本轮/前轮测试构建副本 `/tmp/collector-release-110`：0.201023 GB。保留用于复现；未擅自删除。
- 镜像 `pkhex-alm-collector:dev`：0.774943 GB（含共享层）。
- 镜像 `swsh-lan:latest`：0.415483 GB（含共享层）。
- 镜像 `pkhex-sdk:dev`：1.464071 GB（含共享层）。
- 镜像 `mcr.microsoft.com/dotnet/sdk:10.0`：1.359314 GB（含共享层）。

Docker镜像共享基础层，不能把镜像Size直接相加当作独占空间；`docker system df -v`可查看shared/unique。本次快照中Web运行镜像独占约396.6MB，交换镜像独占约276.1MB，SDK开发镜像独占约104.8MB，另有共享运行时/SDK基础层。Web/交换容器可写层另约31.6MB/1.05MB；没有清理镜像、缓存、日志或备份。

复测：在Pi项目目录执行 `python3 scripts/disk_usage.py`；不访问14TB机械盘路径。大量小型宝可梦文件按4KiB等文件系统块分配，物理占用会高于原始字节总和。

## 功能与回归验证

- 精确沿用运行中的Core/AutoMod二进制，应用编译通过；旧世代Nature/PID等算法未修改。常规主项目构建发现工具子项目obj/bin被默认扫描，已显式排除所有层级bin/obj，防止重复程序集属性与缓存被发布。
- 独立数据副本 `/api/selftest` 全部通过；正常分组抽测24/24。故意损坏副本文件时正确报异常并返回简短原因，生产母版未做破坏测试。
- 队列7项自动测试通过，含HTTP接口、实际子进程事件解析、当前项与完成标记随排序、重发、清理不删文件、运行中拒绝调整、状态保存/恢复；假host验证连接存在时不被闲置关闭、离开后自动关闭、手动停止与日志保留。没有与Switch建立真实交换。
- 浏览器通过队列排序/置顶/清理/空队列同步/冲突提示/运行中禁用、生成与抽测错误短句；打开LAN不写队列；390/768/1440宽度无横向溢出，脚本错误0。
- 原形态库筛选、下载、3个ZIP、输入预览、预构建数量/进度/409错误提示及LAN接收记录回归通过。
- 正式服务实测一对上移/下移操作，已恢复原12项顺序和当前项；3条接收记录不变。服务更新后保持停止，不自动启动。

## 发布和回退

- 版本：根目录VERSION、PkGenerator.csproj均为1.1.0；`GET /api/health`返回1.1.0。
- 发布前备份：`/opt/docker/pkhex-alm/data/release-1.1.0-before-20261207-011254`，含原源码、应用程序集、交换服务及状态/日志快照。
- 新交换服务从接收目录 `queue-state.json` 恢复队列、参数、完成标记和最近日志；历史已发生但与当前队列无法对应的交易不猜测为完成。只按更新后的确认事件标记。
- 本轮授权更新了交换服务代码并重启Web/交换服务；重启前确认无活跃连接和预构建。Core/AutoMod哈希保持，收件文件未改。
- 源码和静态文件同时保存到正式项目；本轮程序集/服务脚本通过容器内替换发布，后续镜像重建使用已提交源码。
