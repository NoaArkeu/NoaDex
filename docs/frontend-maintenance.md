# NoaDex 网页维护指南

## 当前交付范围

当前网页采用木牌、奶油纸张和草地插画，图标统一为 42 个原创 SVG。本轮处理夜晚模式插画的透明边缘，并将交换帮助区的实现说明简化为“感谢 pokeldn。”。依赖源码和许可证原样保留。

树莓派源码位于 `/home/pi/pkhex-alm-collector`，服务静态目录位于容器 `pkhex-alm` 的 `/app/wwwroot`。Windows 工作目录不是 Git 仓库；以树莓派 Git 仓库进行提交和推送。运行中的网页与本地 `wwwroot/index.html`、`library.html`、`preview.js` 对齐。此前未发布的三张参考图布局副本保存在本地 `work/reference-ui/source-pending/`，不可混入当前静态发布。

## 文件与职责

| 文件 | 维护内容 |
| --- | --- |
| `wwwroot/preview.css` | 基础材质、布局、深浅主题与响应式 |
| `wwwroot/preview.js` | 移动原业务控件、导航、预览与主题按钮 |
| `wwwroot/island-icons.js`、`island-icons.css` | 原创图标、动态提示及原生下拉框装饰 |
| `wwwroot/assets/icons/` | 独立 SVG 与共用 sprite |
| `scripts/build_island_icons.py` | 图标原始矢量路径与生成程序 |
| `wwwroot/assets/island/garden-companion-matted.webp` | 外轮廓及两侧腋下透明区域修正后的当前插画 |
| `scripts/refine_garden_companion.py` | 清理纸底、孤立碎点、透明边缘与草地渐隐 |
| `scripts/assets/garden-companion-source.png` | 原参考插画裁片，保留用于重建 |

## 插画与图标的修改

插画重建需要 Pillow、NumPy 和 opencv-python；运行 `python scripts/refine_garden_companion.py`。当前算法显式描出沙奈朵、路牌、灯笼和连续草地的外轮廓，再挖空灯笼提手。在高分辨率下收缩并平滑透明轮廓，将内部颜色延伸至边缘，最后柔化草地两侧和底部，保存为无损 WebP。此前的纸色阈值与连通区域法仍留下附着在轮廓上的浅色残片，用户再次指出后已用描边遮罩替换；不要恢复旧阈值方案，也不要逐像素删除所有浅色，以免破坏头发高光、脸和裙子。

当前引用新文件名 `garden-companion-matted.webp`，避免旧图片缓存；首页脚本版本为 `island-night-5`，图标样式版本为 `woodland-2`。旧 `clean` 和 `contour` 图片仅保留供回溯。若再次更改同名资源，更新对应入口查询版本。夜晚亮度由 `island-icons.css` 的 `.island-companion` 规则控制。检查时应额外将路牌、双臂和灯笼放大，不能仅看缩略首屏。

两侧腋下属于独立的负空间，必须在遮罩中显式挖空，不能误当成裙子的一部分。`scripts/refine_garden_companion.py` 的 `holes` 定义分别沿手臂内缘和裙子外缘围出这两个区域。用户指出旧版的两处残留后，已补齐该遮罩。维护时以原裁片确认深色描边的位置，避免切掉绿色手臂或白色裙子；同时核对实际显示尺寸及放大的局部。证据位于本地 `work/underarm-refinement/`。

图标重建运行 `python scripts/build_island_icons.py`。新增图标使用共用配色、24 像素坐标、圆角深棕轮廓。业务脚本中的旧 emoji 只作为显示适配标记，不使用 emoji 字体渲染。Showdown、输入框内容、原始参数值和后端规则不得因图标修改而改变。

## 验证和发布

先备份将覆盖的源码与运行文件，记录 SHA256，并检查远程是否有并发修改。样式修改仅发布明确列出的静态文件，先资源、后入口；同时保存源码，保证未来镜像构建包含改动。不要重启 Web 或交换容器，也不要清理数据库、队列或收件。

本轮通过 390 与 1440 像素、深浅主题下首页和专题库检查，浏览器错误为 0、写请求为 0，并人工检查夜晚插画。前一轮图标已通过 23 项检查及 12 个布局，保留 12 项队列和 3 条收件。验证证据分别在本地 `work/night-companion/` 和 `work/icons-review/`。这些是网页验证，不代表新的精灵合法性或实体 Switch 交换验证。

发布后从实际服务重新读取入口、脚本、图片及健康状态；确认图片路径已更新、文件哈希一致、母版数量和追踪码策略保持不变，并比较服务启动时间、队列和收件。失败时从 `/home/pi/noadex-ui-backups/` 对应备份恢复入口和旧静态资源。新增无引用资源可以暂留，不执行广泛清理。

## GitHub 同步边界

用户已授权本轮验证后同步 GitHub。只提交这次网页、图标、插画、生成脚本和对应维护文档；先查看暂存差异，不使用 `git add .`。树莓派还有独立的引擎、Android、数据库迁移工作，保留其未提交状态。禁止提交密钥、运行数据、SDK 缓存、bin/obj、构建输出和本地截图。推送前确认远程分支未前进；推送后比较本地提交与远程分支。GitHub 源码同步不等于 Windows ZIP 或 APK 已重新构建。


## 2026-12-11: remaining inner-arm fringe

The current rebuild expands only the arm cutouts by half a source pixel, using a 5x5 elliptical kernel on the 4x mask within source coordinates x=55..133, y=78..115. The lantern handle and lawn mask are preserved. The old underarms asset remains available for rollback. Evidence is in `work/edge-refinement/`: enlarged arm comparisons, 390/1440 light/dark screenshots, browser results, and live-resource hashes. All four browser views passed with no page errors or business write requests. Deployment preserved container start times, exchange state and received records; the vault count was 2494 and tracker policy was `gen9-zero-v1`. The source crop is only 186x190 pixels, so enlarged artwork retains the original raster softness.


## 1.2.0 中文编辑

第一页新增中文搜索下拉和真实合法性检测，维护与发布见 [中文编辑维护指南](chinese-controls.md)。此功能涉及后端，须按功能发布流程替换程序集；此前“仅静态发布、不重启服务”仅适用于纯视觉改动。
