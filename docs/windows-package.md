# NoaDex Windows 独立部署包

当前下载为 [Windows 1.2.1完整包](https://github.com/NoaArkeu/NoaDex/releases/download/noadex-v1.2.1/NoaDex-1.2.1-Windows-x64.zip)，包含中文编辑、推荐道具、招式分组和2494条干净种子。该包的独立启动、7类选项接口、6类合法性接口及390/502/1440界面交互已验证；实体Switch交换未测。下文1.1.1的数量与验证为历史记录。本轮Android图标及卡顿修复不重新构建Windows包。

[下载 NoaDex Windows x64 离线完整包](https://github.com/NoaArkeu/NoaDex/releases/download/noadex-v1.1.1/NoaDex-1.1.1-Windows-x64.zip) · [发布页与SHA256附件](https://github.com/NoaArkeu/NoaDex/releases/tag/noadex-v1.1.1)。

朋友在自己的Windows电脑运行，使用自己的网络和Switch；不连接作者的树莓派。目标Windows 10/11 Intel/AMD x64，运行环境、主母版和专题库随包提供。

将整个ZIP解压到可写目录，双击`START.cmd`，本机浏览器自动打开。`STOP.cmd`停止服务，保留数据。无需Docker、.NET/Python安装器或首次启动在线安装依赖。Web和交换控制面只绑定本机回环地址；游戏交换仅在用户点启动后运行。端口占用时自动换空闲端口，启动窗口显示实际地址。

电脑和Switch连接同一路由器，Windows网络设为专用；如防火墙拦截，可运行`ALLOW-LAN.cmd`，只对本包Python开放专用网络/本地子网需要的UDP端口。访客网络/客户端隔离会影响发现。实体Switch未在此Windows环境完成交换，不承诺每个网络自动可用。

初始主母版3293条，全形态1393变体/3595文件、闪光1331变体、贵重球489变体。初始包从索引引用文件导出，逐文件记录SHA256，不包含作者的交换队列、接收精灵或运行日志。使用后`data/`、`exports/`与`logs/`属于朋友自己，更新前备份。专题库/生成器规则与此前1.1.0保持一致。

打包流程和离线输入见`packaging/windows/BUILD.md`、`scripts/build_windows_bundle.py`。交换host启动源码须包含`swsh-lan/bin/swsh_host.py`，Git忽略规则已作例外，不再漏掉这个入口。交换控制面增加可选`LAN_SERVICE_HOST`；Windows启动器设127.0.0.1，树莓派默认行为保持。

Windows已验证：3293条索引加载、随机抽测24/24、生成雌性爱管侍/阿罗拉九尾/赛富豪、既有引擎自检、爱管侍4状态预构建、网页/专题/队伍预览、390/768/1440宽度、交换host导入和UDP回环、运行中排序保护、手动停止、状态重启恢复、重复启动防多开。浏览器未发出树莓派或外部站点请求。

公网中继Docker容器管理不属于此Windows原生包；使用第四栏LAN直连。天生性格与薄荷/PID的历史限制未改。随包`VERIFY.txt`列出测试范围，`BUILD-INFO.json`记录版本/二进制哈希/运行环境来源，`DEPENDENCIES.txt`记录Python解析版本。
