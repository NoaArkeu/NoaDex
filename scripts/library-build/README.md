# 专题数据库构建与复验

用户在 2026-12-06 明确授权补齐所有可获得的闪光物种及建立贵重球独立库。本工具不属于网站运行依赖，不是计划任务；按需执行。网站无需 Node/Vite。

## 当前数据口径

全国图鉴 #1–#1025，按物种计数。闪光 1001 种 / 1002 个形态条目，原库 873 种，本次增加 128 种（123 种现有生成路径 + 4 种直接配信补充 + 1 种 PA9 原生）。24 种未找到当前版本认可的闪光来源。普通母版 1169 个，逐份复验均通过。

贵重球：PKHeX 内置配信卡 2077 张、直接物种 277 种；含合法进化覆盖 343 种（额外 66 种），445 个形态/闪光条目，107 种有贵重球闪光条目。17 个落盘会归一为普通形态的阿尔宙斯属性标签被排除；不把同一个实际文件重复标成 18 种形态。

本次版本：PKHeX.Core 26.12.2.0，使用当时线上相同 PkGenerator.dll / AutoMod.dll。日期口径是起源世代，不是精确事件发行日，荣誉使用本项目现有评分。不宣称全世界或未来永远不变。

## 持久化路径与恢复

- 普通母版与在线内存索引：`/opt/docker/pkhex-alm/data/master_vault`。
- 构建结果/原始配信卡目录索引/日志/备份：`/opt/docker/pkhex-alm/data/library-build`（NVMe，未访问机械盘）。
- 新库网页与发布副本：`wwwroot/library.html`、`library.js`、`library.css`、`wwwroot/library/`。
- `library/shiny-index.json`、`library/cherish/cherish-index.json` 为浏览和 ZIP 用索引。新库独立于普通母版库；贵重球不覆盖古老普通球/非闪记录。
- 五个特殊闪光补充包括 Keldeo、Meloetta、Volcanion、Zeraora、Enamorus；Volcanion 仅 PA9 原生，单独存放 `native-shiny` / `shiny-files`，不能以 PK9 key 写入普通母版缓存。
- 普通主索引增补前留有 `vault-index-before-supplement-*.json` 备份；分离 PA9 前另有 `vault-index-before-native-separation.json`。仅增补/移动本次新增条目，不清理原始记录。

## 重建步骤

1. 先备份上述目录并查看 git diff。升级后必须从运行容器复制确切版本的三个程序集到一个工具目录。不从 NuGet 偷换版本。
2. 用 .NET 10 SDK 编译独立工具：`dotnet build scripts/library-build/LibraryTools.csproj -p:AssemblyDirectory=/绝对目录/程序集 -p:ToolSource=CherishBuilder.cs.txt -o /工具目录/built`。另两个工具源是 `ShinySupplement.cs.txt` 和 `Audit.cs.txt`；工具源码以 `.cs.txt` 存储，避免主项目自动收集顶层 Program。
3. `complete_shiny.py` 串行通过现有 API 补缺口，保留状态及错误，支持重复运行；这会调用真实生成与落盘，只在获得用户批量构建授权后运行。
4. 运行 CherishBuilder 时将输出映射为 `/out` 或设 `LIBRARY_OUTPUT`。读取内置 `EncounterEvent`，不改球、不改固定身份。合法配信蛋先按 PKHeX 孵化；仅当配信允许随机闪光时尝试闪光，并验证。覆盖 G7/G8/G9 目标与洗翠/Z-A 进化分支，最终写出再重新解析核对身份/形态。可用 `--eggs-only` 在已有索引上补查蛋。
5. ShinySupplement 输入 `/out/shiny-status.json`，输出缺口的可验证事件/GO来源；没有候选和生成失败分别记录，不把失败自动称为锁闪。原生 PA9 必须独立保存。
6. 不直接在运行中的 master_vault 索引上合并：其内存快照后续保存可能覆盖外部写入。确认无后台补全/活跃交换后，备份，短暂停止 Web 容器，原子合并仅验证通过的 PK7/PK8/PK9 补充，再启动 Web 载入索引。不重启 swsh-lan，不改队列和接收文件。
7. Audit 输入 `/vault`（只读普通母版）、`/build`（构建目录），所有导出文件必须通过合法性、物种、形态、闪光和 SHA256 核对；存在差异不发布。
8. 发布只选择索引引用的文件，打包每库 ZIP。ASP.NET 默认不直接服务 pk8/pa9 扩展名；静态单只下载使用 `.pk8.bin` / `.pa9.bin` 传输别名，并用 `<a download="真实文件名.pk8">` 保持下载后的正确格式。二进制内容不变，ZIP 内保留真实扩展名。普通母版仍走原 `/api/vault/file/`。
9. 同步静态文件到源码和容器 `/app/wwwroot`，更新资源版本参数，验证筛选、下载文件名/字节、ZIP、主页面入口及 LAN 原日志/接收列表。

## 边界

不是任天堂服务器认证。固定配信 OT/PID 保留；HOME Tracker 沿用原项目本地占位处理。禁止把本地合法性分析当作原生领取证明。库中母版不是已应用某支队伍配招的成品；不能把每个容器直接送进剑盾。严格闪光请求使用 ForceShiny；最高荣誉保留 Gen1–6 原有 NGC/古老优先规则。


## 2026-12-07：形态级流程替代只按编号的口径

1. `FormRoster.cs.txt` 枚举各版本个人表、机制性别、霜奶仙糖饰；原生换装/搭档形态使用上下文后缀。
2. `complete_variants.py` 通过当前API串行补齐可解析形态及两种闪光状态，状态文件可恢复，不修改运行中索引。
3. `CompleteForms.cs.txt` 复用已部署相同程序集、显式形态/性别和实际遭遇补齐；原生格式单独保存，写出再按真实容器解析验证。`CherishForms.cs.txt` 从合法贵重球来源扩展可变化形态。
4. `ExportForms.cs.txt` 只读取被原索引引用的原贵重球文件，不把历史候选残留当作活跃母版。分别统计物种、变体、文件。
5. `VerifyForms.cs.txt` 校验实际字段和SHA256，并导出GameVersion映射及地球奖章标志供合并使用。
6. `merge_form_cache.py` 在服务空闲时备份并短暂停止Web，原子增加缺失PK7/8/9容器/状态。糖饰不是现有主缓存键的一部分，原生格式不可硬塞PK9。
7. 发布三个索引与ZIP，只发布索引引用的文件，使用.bin传输别名及正确download文件名。范围与建议见 `docs/form-completion-review.md`。

工具源码用 `.cs.txt`，通过 `-p:ToolSource=FormRoster.cs.txt` 等选编译目标，不自动并入Web程序集。

1.1.3起：所有九代输出（PK9/PA9）Tracker必须为0；Track帮助方法在九代只清零，不随机补码。清零后合法性不通过则排除该候选，不能放宽检查。本轮按现有文件隔离不合规来源，未重新生成全部来源；专题库覆盖数相应减少。旧的占位方式说明仅作为历史记录。
