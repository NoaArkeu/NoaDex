# NoaDex 构筑台界面

2026-12-08 按用户要求安装并应用 Google 官方 [gemini-frontend-design](https://github.com/google-gemini/demolab/tree/main/skills/gemini-frontend-design)。

深蓝导航承担品牌与四个功能入口，钴蓝用于主要操作；浅色工作区与深色主题共用语义颜色变量。桌面把配置、能力分配、招式分区，右栏集中生成与 Showdown 预览；手机按阅读顺序排列。专题库与整队检查弹窗使用相同样式。

维护文件：

- `wwwroot/preview.css`：主题、组件与响应式。
- `wwwroot/preview.js`：移动现有控件并补充配置概览，不改变生成请求或后端规则。
- `wwwroot/library.css`、`wwwroot/team-review.css`：专题库和整队检查。
- `wwwroot/index.html`、`wwwroot/library.html`：样式资源版本与专题页面文案。

无新增 Node/Vite 构建流程、外部字体或图片请求。主题继续使用原 localStorage 键；经典版入口及 `/preview.html` 兼容入口保留。Windows 与 Android 后续构建复用此网页源码，旧发行包不会自动更新。

验收：

- 原首页内联业务脚本（统一换行后）、全部控件 ID 与内联点击处理器保持一致。
- 390、768、1024、1440 像素宽度分别检查四个功能页，共 16 种布局，无页面横向溢出。
- 已查看桌面、手机、深浅主题、专题库和整队检查的实际浏览器截图；主题刷新记忆、设置展开正常。
- Modest Nature、32 制六维预览及生成请求参数保留。测试拦截写请求，没有实际调用生成、启动交换、清理队列或补库。
- 读取树莓派真实 API：2494 条母版、12 项队列、3 条收件下载入口及原有交换日志正常显示。
- 浏览器未捕获脚本异常。静态发布前备份源码与容器文件，发布后核对哈希、服务健康及交换状态。

此轮是界面调整，生成合法性与实机 Switch 交换结论沿用各自的独立验收记录。
