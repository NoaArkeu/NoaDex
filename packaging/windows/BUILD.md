# Windows 离线分发包

本目录为Windows启动模板，不修改线上树莓派配置。运行包为Windows x64，无需安装Docker、.NET或Python。当前程序版本1.2.1，品牌NoaDex／诺亚图鉴。

打包输入：正式源码、相同Core/AutoMod版本的已发布DLL、仅索引引用母版的干净种子ZIP、微软ASP.NET Core Windows x64完整运行时ZIP、Python 3.12 Windows嵌入包、已解析的Windows Python依赖目录。

`scripts/build_windows_bundle.py --help`列出路径参数。先从运行实例只读导出干净种子（master_vault索引和它引用的文件），并生成seed-manifest.json中的SHA256；不复制exports、received、queue-state.json、运行日志或browse缓存。种子提取前后核对原索引未变化。所有输入先准备好，再向不存在的新目录组装。

运行时使用微软官方releases.json提供的下载URL与SHA512，组装脚本核验SHA512。Python来自https://www.python.org/downloads/release/python-31210/ 的64位embeddable ZIP。Python依赖使用swsh-lan/requirements.txt中非editable项目，并固定实际解析出的依赖版本，保留dist-info中的许可证。vendor/LDN源码直接随包，仅LAN模式不需要安装Linux netlink组件。

必须包含swsh-lan/bin/swsh_host.py，不能被全局bin/忽略规则漏掉。不要将维护者机器上的bin/obj或系统SDK放进包。

NoaDex.ps1自动选择本机空闲端口，Web与交换控制接口仅绑定回环。只有用户在页面启动交换才运行游戏host；ALLOW-LAN.cmd为用户按需配置本地专用网络的UDP防火墙规则。公网Docker中继管理不纳入Windows包。

交付前在Windows实测START/STOP、母版计数、抽测、真实生成、浏览器与手机布局、host导入/UDP回环。再停止并清除测试副本中的状态，重新从干净种子组装ZIP，并在另一个带空格/中文的目录解压测试。实体Switch交换必须另行实测，不能用UDP回环代替。

最终随包保留项目/交换组件源代码及许可证、BUILD-INFO.json、DEPENDENCIES.txt、VERIFY.txt，并给ZIP生成SHA256。不要把运行日志、测试精灵或维护者PID/IP记录放进交付包。
