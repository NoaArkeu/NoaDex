# NoaDex Android 实验版

最新本地构建为 **1.1.3-alpha1**（versionCode 11301），包含共用引擎零追踪码约束、2494条干净种子、专题库清理与旧库备份隔离。新版APK内1083个九代文件逐份检查，非零追踪码0、合法性错误0。构建成功；本轮模拟器未能连接ADB，覆盖安装迁移的Android运行时复验未完成。以下1.1.2-alpha1下载和运行时报告为旧版本记录，不作为新包运行证明。

[下载Android APK](https://github.com/NoaArkeu/NoaDex/releases/download/android-v1.1.2-alpha1/NoaDex-1.1.2-alpha1-Android.apk) · [发布页、校验值与对应源码](https://github.com/NoaArkeu/NoaDex/releases/tag/android-v1.1.2-alpha1)。这是预发布测试包，桌面稳定版本不变。

这是手机本地运行版本：APK 包含 .NET Android 引擎、Python LAN host、网页和干净的数据库种子。手机不需要连接作者树莓派、安装 Docker、Termux 或额外下载运行环境。没有改动桌面端的收藏评分、性格/PID、起源与合法性规则。

## 安装与使用

目标 Android 8.0+、64位 ARM 手机（arm64-v8a）；同一 APK 也包含用于模拟器验证的 x86_64。32位 Android 不支持。首次启动解压资源可能稍慢。允许安装 APK，运行时允许交换通知，方便从通知栏返回或停止交换。

先让手机与 Switch 连同一普通 Wi-Fi，避开访客网络/客户端隔离。手机生成 PK8 并发送到第四栏，选择本机 Wi-Fi IPv4，启动交换；Switch 在剑盾内按 L + R + 左摇杆进入 LAN 模式，再搜索连接交换。停止按钮与通知栏停止均会关闭会话；退出页面不是停止交换。闲置自动关闭仍由服务端控制。

热点也可以尝试：打开手机热点，Switch 连接这个热点，刷新第四栏“手机网络与UDP诊断”，选择热点接口的 IPv4 后启动。能否发现受手机热点接口暴露、厂商省电策略及热点客户端隔离影响。内部 UDP 回环通过只说明本机 socket 可用，不能证明 Switch 搜索或实际交换成功。实体手机/热点/Switch 交换尚未完成验证。

下载生成文件、专题 ZIP 和已收到精灵时，使用 Android 系统保存对话框选目录；导入 TXT 使用系统文件选择器。数据库、队列、日志及接收文件存于应用私有目录；普通覆盖安装保留这些数据，卸载/清除应用数据会删除它们。此实验版尚无全应用数据备份入口，卸载前先单独导出所需文件。

## 已接入与边界

- 复用全部 `Engine/*.cs`，相同 PKHeX.Core 26.12.2.0 / AutoMod 二进制；PK7/PK8/PK9 生成、整队文本预览、形态/闪光/贵重球专题库、母版索引筛选/下载、重铸和形态清单预构建。
- 初始主母版3293条，专题库1393形态变体/3595文件；不含作者队列、接收精灵、交换日志。运行后数量可能增加。
- 原 Python 队列管理、运行时排序保护、手动停止、闲置自动关闭、日志与状态持久化、已收到精灵列表/下载继续复用。前台交换服务持有 Wi-Fi/多播锁并显示通知。
- Android 新增 API 仅限本机：网络接口、UDP内部回环和手机自检。界面与两个控制面 HTTP 服务均绑定127.0.0.1，交换使用原 LAN UDP 协议。
- 桌面 Docker 公网中继控制与45项桌面审计未接入手机，按钮明确禁用；使用24只随机抽测或手机本地生成自检。手机自检是3只代表生成+24只母版抽测，不冒充桌面全部自检。
- 已知天生性格与薄荷/PID的既有约束照旧；本次没有顺手重写相关逻辑。没有验证任意输入、全部母版或所有手机的兼容性。

## 维护与构建

Android 只增加薄适配层，不复制 Engine；网页仍为原生 HTML/CSS/JS，没有 Node/Vite 构建。`scripts/prepare_android.py` 从仓库打包网页和 Python 源码，唯一 host 补丁是在主循环增加协作停止事件；上游循环变化时脚本会失败，要求重新审查，避免悄悄套错补丁。

已验证工具链：.NET SDK10.0.404、Android workload36.1.2、Android SDK平台36/Build-tools35、JDK21、Gradle8.14.3、AGP8.10.1、Chaquopy17.2.0、构建Python3.12。目标API36，最低API26。Android Python专用依赖固定于 `android/PythonHost/host/build.gradle`：pycryptodome3.21.0、zstandard0.22.0、trio0.33.0、pyserial3.5、websockets17.1；前两者使用可用的Android原生轮子，桌面依赖不变。

准备相同已测试版本的 PKHeX.Core.dll / PKHeX.Core.AutoMod.dll 和 Windows离线包的 `master-vault.zip`。不能直接使用树莓派的Linux ARM二进制。构建示例（路径自行替换）：

```powershell
dotnet workload install android
./scripts/Build-Android.ps1 -Assemblies C:/build/published -Seed C:/build/master-vault.zip -AndroidSdk C:/Android/Sdk -JavaSdk C:/Java/jdk-21 -Python C:/Python312/python.exe -Gradle C:/gradle-8.14.3/bin/gradle.bat
```

`android/Generated/`、Gradle缓存、APK、keystore及本机SDK配置不提交。Generated中的 `build-manifest.json` 记录打包输入SHA256。签名安装包为供侧载测试的Debug实验包，不作为商店正式版；更新需保留签名证书，正式发布再配置独立稳定签名和发布流水线，不把密钥放进仓库。

APK复用原组件许可证；PKHeX.Core为GPL-3.0-or-later，AutoMod和交换组件的原始源码/通知继续保留。发布同时提供本项目对应源码及所用AutoMod源码归档，不能用改名消除依赖致谢。网页的中文名称、资源归属等沿用原项目。

## 验证

验证在Android35 x86_64模拟器内执行真实.NET/Python运行时，没有调用树莓派后端。`scripts/verify_android_runtime.py` 在adb转发的本机API上运行，结果保存在 `docs/android-runtime-verification.json`。ARM64原生库已打包；ARM64实体手机未在此环境运行。

测试报告和发布说明区分“生成/合法性通过”“UDP host启动通过”与“实体Switch完整交换通过”。只有实际完成交易才能把最后一项改为通过。

本次已通过：24/24随机合法性抽测、3/3代表生成、元数据查询无额外解析、重铸、实际PK8系统保存、接收列表/原字节下载、host启动/下一只重启/手动停止/闲置关闭、运行中排序保护、后台前台服务通知、进程重启后队列与日志恢复。模拟器UDP转发另验证过1360字节发现应答及加密挑战；未完成实体Switch交换。


## 1.2.1 ?????2026-12-12?

????? [1.2.1 ???](https://github.com/NoaArkeu/NoaDex/releases/tag/noadex-v1.2.1)?Windows 1.2.1?Android 1.2.1-alpha1?????????????PKHeX ?????????/?????????????2494??????????gen9-zero-v1???????????????????

Windows?????7????6?????????????390/502/1440????????????Android APK???????????????????????????????????????????Android??????????Switch?????????????????????????


## 1.2.1-alpha2 ?????2026-12-12?

?????????????????????? `noa.png` ??????????????? `android/artwork/noa-avatar-source.png`??????? `launcher-preview.png`?`scripts/build_android_icon.py` ?? Pillow ?????????????????????????? Android 8+ adaptive icon???108dp?????????64dp?????????????????????????????????

Android ?????1.2.1-alpha2?versionCode12102??? Manifest ? icon/roundIcon???ID??????????????????????????????????Android????????APK??/????????????Android???????????
