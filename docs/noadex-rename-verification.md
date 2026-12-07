# NoaDex 1.1.1 改名与兼容验证

用户选定NoaDex／诺亚图鉴，并在GitHub将仓库改为 `NoaArkeu/NoaDex`。Git远端已更新，README、页面品牌和Windows包同步使用新名称。

已验证：

- 原仓库API地址跳转到NoaArkeu/NoaDex；旧windows-v1.1.0-r1下载链接仍返回HTTP200，文件长96,985,097字节。
- 首页/专题库/预览入口标题为NoaDex；页面保留主题和接收存档偏好旧键，不丢设置。
- 原项目发布编译与精确部署依赖编译通过，Core/AutoMod哈希保持；IdentityReroller内容未改。
- 树莓派运行版本1.1.1，3293份主缓存；同种子1153088367的24只抽测全部合法且元数据一致。原形态库/下载/三个ZIP/公母输入/手机布局及预构建进度回归通过。
- 发布仅更新Web；交换服务未重启。队列、当前项、日志、3条收件记录与部署前一致。
- Windows包版本1.1.1，使用NoaDex.ps1、START.cmd和STOP.cmd，批量下载名改为NoaDex_Batch。Windows新品牌、3293份主缓存、24/24抽测、真实公母批量生成及原引擎自检通过。
- 最终ZIP在中文和空格目录全新解压运行成功，初始队列/收件为空。测试生成文件/状态不进入交付ZIP。实体Switch交换未在Windows完成实测，仍按原部署说明提示。

下载：[NoaDex-1.1.1-Windows-x64.zip](https://github.com/NoaArkeu/NoaDex/releases/download/noadex-v1.1.1/NoaDex-1.1.1-Windows-x64.zip)，96,804,808字节。

SHA256：`2a7f96ea5a378520c748ae42cee7fd140cfb18576faf645e2a35738824be6292`。

兼容边界：内部程序集仍叫PkGenerator.dll，旧服务器目录、容器名、API路径、母版格式和历史Release名称保留；只在产品品牌和新分发文件中改名。PKHeX.Core／AutoMod／pokeldn等依赖声明、源代码和许可证继续保留。

线上Web回退备份：`/opt/docker/pkhex-alm/data/noadex-1.1.1-before-20261207-142320`。本次没有删除或搬迁用户数据。
