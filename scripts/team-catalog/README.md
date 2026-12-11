# 输入预览词表维护

仅在 PKHeX 升级或词表需要更新时运行，不属于网页运行或发布的必要构建步骤。无 NuGet 包引用。

1. 复制运行中 pkhex-alm 的 `/app/PKHeX.Core.dll` 到临时目录，避免使用不匹配的 NuGet 版本。
2. 用 .NET 10 SDK 运行：`dotnet run --project scripts/team-catalog/ExportCatalog.csproj -p:CoreAssembly=/绝对路径/PKHeX.Core.dll -- /绝对路径/wwwroot/team-catalog.json`。
3. 对照词表 version / dllSha256，修改首页 team-review.js 资源版本和脚本内词表缓存版本，发布静态文件。
4. 核对后端分段、中文规范化、Showdown 默认值、智能 IV、32 制换算、Mega 石替换规则，回归中英文、形态和错误输入。

此文件只导出静态名称，不执行生成、写 exports 或启动交换。

导出器源码使用 `.cs.txt`，由工具项目显式编译，避免被主 Web 项目的 `**/*.cs` 自动收集。
