<div align="center">

<img src="docs/images/claude-mascot.png" width="104" height="104" alt="克劳德之窗的 Claude Q 版人物头像" />

<h1>克劳德之窗</h1>

<p>
  <strong>把 Claude、Codex、Antigravity、OpenCode 的会话放在一处的看板与 Windows 玻璃浮窗</strong><br />
  一眼掌握所有并行会话的真实状态——在等你回复、刚完成、报错还是正在思考——告别侧边栏里反复展开与滚动查找。
</p>

<p>
  <img src="https://img.shields.io/badge/version-0.2.34-D97757?style=flat-square" alt="Version 0.2.34" />
  <img src="https://img.shields.io/badge/Claude_Desktop-Plugin-1F1E1D?style=flat-square" alt="Claude Desktop Plugin" />
  <img src="https://img.shields.io/badge/platform-Windows_10_%2F_11-2A78D6?style=flat-square" alt="Windows 10 / 11" />
  <img src="https://img.shields.io/badge/UI-WPF_%2B_Composition-2E9E4F?style=flat-square" alt="WPF + Windows.UI.Composition" />
  <img src="https://img.shields.io/badge/runtime-Zero_Dependencies-6E6D67?style=flat-square" alt="Zero Dependencies" />
  <a href="https://linux.do/"><img src="https://img.shields.io/badge/community-LINUX_DO-9A5B14?style=flat-square" alt="LINUX DO 社区" /></a>
</p>

<p>
  <a href="#核心特性">核心特性</a> &nbsp;·&nbsp;
  <a href="#界面预览">界面预览</a> &nbsp;·&nbsp;
  <a href="#快速安装">快速安装</a> &nbsp;·&nbsp;
  <a href="#使用指南">使用指南</a> &nbsp;·&nbsp;
  <a href="#工作原理">工作原理</a> &nbsp;·&nbsp;
  <a href="#开发指南">开发指南</a>
</p>

<br />

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/hero-dark.png" />
  <source media="(prefers-color-scheme: light)" srcset="docs/images/hero-light.png" />
  <img src="docs/images/hero-light.png" alt="session-board 完整窗口与玻璃浮窗预览" width="100%" />
</picture>

<p>
  <sub>左：完整窗口 &nbsp;|&nbsp; 右上：浮窗落卡提醒 &nbsp;|&nbsp; 右下：展开后的实时会话动态列表（随 GitHub 主题自动切换浅 / 深色）</sub>
</p>

</div>

---

## 核心特性

当你同时推进多个项目的 AI 编程会话时，最耗神的不是等待模型输出，而是不断切回各个工具、在侧边栏各个分组里翻找「哪个在等我确认、哪个刚跑完、哪个报错卡住了」。**克劳德之窗（session-board）** 通过 **内置面板** 与 **Windows 独立浮窗** 两种形态彻底解决这个问题：

| 维度 | 亮点说明 |
| :--- | :--- |
| **一眼看到谁在等你** | 界面以暖灰色为主，只有在等你的会话整块用重点色，并写明它问了什么、想做什么。出错和完成只在符号上用颜色，运行中和停下的不用颜色。 |
| **优先级自动归类** | 跨所有项目聚合会话，按处理紧急度排序：**等你处理 → 出错 → 完成未读 → 运行中 → 已停下**，一秒聚焦最该处理的任务。 |
| **自动接入别的工具** | 电脑上用过 Codex、Antigravity、OpenCode 就自动认出来，它们的会话和 Claude 的排在同一张表里，每行标着是哪个工具的，点一下就打开那个会话。点左上角的标记选显示哪几个工具，T3 Code 也在里面。 |
| **没有 Claude 也能用** | 窗口可以单独装进开始菜单，不需要 Claude，照样看 Codex、Antigravity、OpenCode 的会话、token 和剩余额度，见[快速安装](#快速安装)。 |
| **重点色可以选** | 五种颜色照各家自己的来：Claude 的陶土色、Codex 的黑白、Antigravity 的蓝、OpenCode 的灰、T3 Code 的黑白，左上角的标记跟着一起换。 |
| **双形态无缝协同** | 支持聊天旁的 Claude 内置面板与小组件（`/session-board`），也支持脱离 Claude 独立存在的 Windows 原生窗口与顶置浮窗（`/session-board-window`）。 |
| **实时进度与一键停止** | 浮窗卡片第二行直出各会话当前动作（`正在思考`、`已搜索“…”`、`已读 README.md` 或回复首行），悬停即可一键关注、跳转或 **远程停止** 当前轮次。 |
| **今日 token 与转速表** | 完整窗口最下面和浮窗工具条上写着今天用掉多少 token，旁边一块赛车转速表指着现在每分钟用多少：一格一百万，6.5 往上是红区。Claude、Codex、OpenCode 加在一起，桌面端、终端和子代理的请求都算，悬停看缓存读取、缓存写入、输出、输入各占多少。 |
| **订阅还剩多少** | Claude、Codex、Antigravity 的订阅各有一块油表，指着剩得最少的那一档，剩 15% 以内进红区。悬停看每一档剩多少、什么时候恢复。 |
| **每天用了多少 token** | 「用量」页像 GitHub 的提交图一样一天一格，用得越多颜色越深，最多的几天是红色；指着哪一格就看那天各工具用了多少，最多往前看一年。 |
| **用 token 攒卡抽贴纸** | 每用掉 5 亿 token 能抽一张像素贴纸，一共 40 张，从白到彩分七档。工具条上的小卡露出来多少，就是攒了多少，攒够了点它，掉下来一扇窗户，拿锤子砸开就是抽到的。抽到的收在「贴纸」页，挑一张能贴在浮窗上。 |
| **玻璃浮窗与物理动效** | 浮窗的工具条和卡片是浮在桌面上的玻璃：系统背景模糊、半透明底色、一圈细环和跟着指针的高光，右键可切换清透 / 标准 / 雾面。完整窗口用实色底，只有滚动后的标题栏是玻璃。DWM 垂直同步统一帧时钟、弹簧变形、惯性甩动、三边磁吸胶囊与局部精准刷新。 |
| **多屏混合 DPI 自适应** | 内置 `PerMonitorV2` 声明，在 150% 笔记本屏与 100% 外接屏间自由拖拽不发虚，跨屏磁吸与停靠比例精准换算。 |
| **零额外依赖、即装即用** | 无需安装额外运行时或预编译二进制；首次打开独立窗口时自动调用 Windows 自带 `.NET Framework 4` 编译器（`csc.exe`）按需编译并缓存。 |

---

## 界面预览

### 动态演示

<div align="center">
  <a href="https://cdn.jsdelivr.net/gh/ROTl24/session-board@main/docs/images/film.mp4"><img src="docs/images/film.webp" alt="37 秒演示：浮窗吸顶、会话提醒、跳转到 Claude 和 Codex、查看用量、抽贴纸" width="100%" /></a>
  <br />
  <sub>浮窗吸到顶边 → 会话提醒 → 点卡片跳到 Claude 和 Codex → 查看用量与剩余额度 → 抽贴纸并贴到浮窗上（<a href="https://cdn.jsdelivr.net/gh/ROTl24/session-board@main/docs/images/film.mp4">高清视频，有声音，37 秒</a>；会话与用量为演示数据）</sub>
  <br /><br />
</div>

<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/demo-dark.gif" />
    <source media="(prefers-color-scheme: light)" srcset="docs/images/demo-light.gif" />
    <img src="docs/images/demo-light.gif" alt="浮窗动态演示：会话完成提醒、展开列表、实时动态、悬停停止与吸顶胶囊" width="640" />
  </picture>
  <br />
  <sub>会话跑完铃铛轻摇落卡 → 点铃铛叠成卡片栈 → 展开列表看实时动态 → 悬停露出关注 / 跳转 / 停止 → 拖到顶边吸成胶囊</sub>
</div>

### 完整窗口：浅色与深色双主题

跟随 Windows 系统浅色 / 深色模式自动切换。在等你的会话排在最上面，用同一块重点色垫着；出错、完成、运行中的接着往下排，靠左边的符号区分，不再写分组标题；停下的收在一行可以展开的标题下面。显示的工具不止一种时，每行左边标着是哪个工具的。支持「全部 / 关注」快速筛选、悬停一键星标、置顶以及一键收起为浮窗。列表往下滚时，标题栏变成一条玻璃，透出底下模糊过的内容。

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/full-light.png" alt="完整窗口浅色主题" width="92%" />
      <br />
      <sub><strong>浅色模式 · Light</strong></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/full-dark.png" alt="完整窗口深色主题" width="92%" />
      <br />
      <sub><strong>深色模式 · Dark</strong></sub>
    </td>
  </tr>
</table>

<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/full-states-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset="docs/images/full-states-light.png" />
    <img src="docs/images/full-states-light.png" alt="完整窗口只看关注与数据过期提示、还没有数据的空状态" width="92%" />
  </picture>
  <br />
  <sub><strong>只看关注 · 数据过期</strong> — 超过 1 分钟没有新数据时顶部写明停在何时、为什么 &nbsp;|&nbsp; <strong>还没有数据</strong> — 首次安装尚无会话写入时</sub>
</div>

### 用量页：剩余额度与每天的 token

上面是各家订阅的每一档还剩多少、什么时候恢复；下面一天一格，一列是一周。窗口越宽，看到的周数越多，最多一年。

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/full-usage-light.png" alt="用量页浅色主题：各订阅的剩余额度，和每天用了多少 token 的格子图" width="92%" />
      <br />
      <sub><strong>浅色模式 · Light</strong></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/full-usage-dark.png" alt="用量页深色主题" width="92%" />
      <br />
      <sub><strong>深色模式 · Dark</strong></sub>
    </td>
  </tr>
</table>

### 抽卡与贴纸册

点工具条上的小卡，卡掉到工具条下面，她站在窗户里看着你。拿锤子砸玻璃：碎了，就是现在这个颜色；没碎，颜色至少升一档，越稀有的越要多砸几下。升到红、金、彩以后玻璃会硬一小会儿，这时砸上去只会弹开，不算一下。每一档碎开的样子和声音都不一样。抽到的在「贴纸」页里按档次排好，没抽到的只有一个形状。

<table>
  <tr>
    <td align="center" width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/island-card-dark.png" />
        <source media="(prefers-color-scheme: light)" srcset="docs/images/island-card-light.png" />
        <img src="docs/images/island-card-light.png" alt="上：抽到一张紫色的卡；下：小黄鸭贴纸贴在浮窗工具条的左头" width="92%" />
      </picture>
      <br />
      <sub><strong>抽到一张</strong>（上）&nbsp;|&nbsp; <strong>贴在浮窗上</strong>（下）</sub>
    </td>
    <td align="center" width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/full-stickers-dark.png" />
        <source media="(prefers-color-scheme: light)" srcset="docs/images/full-stickers-light.png" />
        <img src="docs/images/full-stickers-light.png" alt="贴纸页：抽到的贴纸和没抽到的形状，点开的一张写着名字和一句话" width="92%" />
      </picture>
      <br />
      <sub><strong>贴纸页</strong></sub>
    </td>
  </tr>
</table>

### 浮窗：全状态交互

浮窗始终置顶。工具条和卡片是浮在桌面上的玻璃：背后的桌面经系统模糊，再盖一层半透明底色、上沿的一层柔光和一圈 1px 细环；指针移上去，玻璃上跟着亮起一团柔光。在等你的会话整张卡片点亮成重点色。在工具条上点右键可以换玻璃的通透程度：

<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/island-glass-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset="docs/images/island-glass-light.png" />
    <img src="docs/images/island-glass-light.png" alt="浮窗玻璃的清透、标准、雾面三档" width="94%" />
  </picture>
  <br />
  <sub><strong>清透</strong> — 底色最薄，背后的颜色透出来 &nbsp;|&nbsp; <strong>标准</strong>（默认） &nbsp;|&nbsp; <strong>雾面</strong> — 底色最厚，背后再花也看得清</sub>
</div>

<br />

以下预览随 GitHub 主题自动呈现浅色 / 深色效果：

<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/island-toolbar-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset="docs/images/island-toolbar-light.png" />
    <img src="docs/images/island-toolbar-light.png" alt="浮窗工具条的三种状态" width="94%" />
  </picture>
  <br />
  <sub><strong>工具条</strong> — 有人等你（铃铛上的角标是重点色，数字是有几个） &nbsp;|&nbsp; 都在运行（转圈） &nbsp;|&nbsp; 全部停下（换成工具的标记，转速表回到 0、暗下去）。左边的小表是剩余额度，右边的是现在的速度，再右边是攒着的卡：第一张图里能抽，后两张还没攒够</sub>
</div>

<br />

<table>
  <tr>
    <td align="center" width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/island-stack-dark.png" />
        <source media="(prefers-color-scheme: light)" srcset="docs/images/island-stack-light.png" />
        <img src="docs/images/island-stack-light.png" alt="浮窗卡片堆叠态" width="100%" />
      </picture>
      <br />
      <sub><strong>卡片堆叠</strong> — 点击铃铛展开，最紧急卡片置顶完整显示，下方叠露两层卡边</sub>
    </td>
    <td align="center" width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/island-alert-dark.png" />
        <source media="(prefers-color-scheme: light)" srcset="docs/images/island-alert-light.png" />
        <img src="docs/images/island-alert-light.png" alt="浮窗智能提醒态" width="100%" />
      </picture>
      <br />
      <sub><strong>智能落卡提醒</strong> — 会话完成、等待或出错时铃铛轻摇，自动滑落最紧急卡片，6 秒收回</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/island-spread-dark.png" />
        <source media="(prefers-color-scheme: light)" srcset="docs/images/island-spread-light.png" />
        <img src="docs/images/island-spread-light.png" alt="浮窗展开列表态" width="100%" />
      </picture>
      <br />
      <sub><strong>实时动态列表</strong> — 点击卡片栈展开最多 6 张，第二行直出实时工具调用与回复首行</sub>
    </td>
    <td align="center" width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/images/island-hover-dark.png" />
        <source media="(prefers-color-scheme: light)" srcset="docs/images/island-hover-light.png" />
        <img src="docs/images/island-hover-light.png" alt="浮窗卡片悬停操作" width="100%" />
      </picture>
      <br />
      <sub><strong>悬停快捷操作</strong> — 左上 <code>×</code> 暂移，右侧 <code>★</code> 关注、<code>↩</code> 跳转回复；运行中的会话另有 <code>■</code> 停止（见动态演示）</sub>
    </td>
  </tr>
</table>

<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/island-dock-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset="docs/images/island-dock-light.png" />
    <img src="docs/images/island-dock-light.png" alt="浮窗吸在顶边、左边、右边的胶囊，以及指针移入后展开" width="94%" />
  </picture>
  <br />
  <sub><strong>三边磁吸胶囊</strong> — 拖近或轻甩至屏幕顶边、左边或右边自动吸边缩成极简胶囊（顶边横排、左右竖排），有人等你时整颗点亮；指针移入展开（右上）、离开约 0.6 秒收回</sub>
</div>

---

## 快速安装

### 不用 Claude

1. [下载源码 ZIP](https://github.com/ROTl24/session-board/archive/refs/heads/main.zip)，整个解压出来。
2. 双击里面的 `install.cmd`。Windows 可能先问要不要运行它，允许就行。

几秒后「会话看板」就打开了，以后从开始菜单打开。窗口是用 Windows 自带的编译器在你电脑上现编译的，安装时不联网，也不要管理员权限；装好以后，解压出来的文件夹可以删掉。

- **更新**：下载新的 ZIP，再双击一次 `install.cmd`。设置和攒的卡都还在。
- **开机自动打开**：按 `Win + R`，输入 `shell:startup`，把开始菜单里的「会话看板」复制到打开的文件夹里。
- **卸载**：退出看板，删掉 `%LOCALAPPDATA%\Programs\SessionBoard`、开始菜单里的「会话看板」和 `%USERPROFILE%\.session-board`（设置、攒的卡和贴纸都在这里）。

### 用 Claude 桌面版

```bash
claude plugin marketplace add ROTl24/session-board
claude plugin install session-board@session-board
```

安装完成后，**新开或重新打开**一个 Claude 桌面端会话即可生效。更新到最新版：

```bash
claude plugin marketplace update session-board
claude plugin update session-board@session-board
```

更新后重新打开正在用的 Claude 会话，再运行一次 `/session-board-window` 换掉旧窗口。没换掉的旧窗口读不到新版写的数据，会一直提示「数据停在 N 分钟前」。

两种都装也行：看板只开一个，设置和攒的卡是同一份。

### 快捷指令

| 指令 | 作用 |
| :--- | :--- |
| `/session-board` | 打开 Claude 桌面端内置看板面板（面板和独立窗口都没开时，只为关注提醒每 2 分钟读一次列表；没有关注的会话就不读） |
| `/session-board-window` | 打开独立的 Windows 看板窗口 / 浮窗（也可点击面板上的「独立窗口」按钮） |

---

## 使用指南

### 会话状态分组

会话依据 Claude 桌面端侧边栏标记自动归类，分组顺序即推荐处理优先级：

| 分组 | 含义 | 说明 |
| :--- | :--- | :--- |
| **等你处理** | 正在等你批准操作或回答问题 | 排在最前，用重点色点亮，写明它问了什么、想做什么 |
| **出错** | 会话执行过程中发生错误 | 紧随其后提醒排查 |
| **完成未读** | 已完成回复，你尚未点开查看 | 排在运行中之前 |
| **运行中** | 模型正在思考或调用工具 | 浮窗卡片第二行实时展示当前动态 |
| **已停下** | 已读空闲的历史会话 | 「全部」仅列 24 小时内；「只看关注」不限时间；完整窗口默认折叠 |

同一组里按最后活动时间从新到旧排；运行中的按开始运行的先后排，不会因为一直有新动静而来回换位置。

> 未带桌面端侧边栏标记的会话，自动按运行状态分为「运行中」与「已停下」。

### 1. 内置面板与小组件

- **手动按需打开**：面板不会自动弹出，通过 `/session-board` 随时呼出。这里只列 Claude 的会话，别的工具的会话、剩余额度和 token 用量在独立窗口里看。
- **一键关注与跳转**：每行带 `☆` 关注按钮；点击会话标题通过系统打开 `claude://` 链接，直接切到对应会话。
- **关注提醒**：已关注的会话状态变化时会弹出系统提示。面板或独立窗口开着时，会话列表每 5～15 秒刷新一次；都没开时每 2 分钟一次。本会话自身状态变化时立即刷新。
- **小组件模式**：仅展示紧凑文字列表，行数不足时末尾自动提示剩余未列出数量。

### 2. Windows 独立窗口与浮窗

#### 完整窗口
- 支持顶部「全部 / 关注 / 用量 / 贴纸」切换、一键收起为浮窗、窗口置顶。
- 点左上角的标记，选显示哪几个工具（见[别的工具](#4-别的工具)）和[重点色](#5-重点色)。这台电脑上只用过一种工具时，菜单里只有颜色，行上也不标是哪个工具的。
- 一行一个会话：左边的符号是状态，第二行写它现在说的话，右边是时间和项目。在等你的写「等了多久」，话长时最多显示三行；停下的几行时间相同时只写一次。
- 鼠标移到会话行上，右侧时间戳切换为 `☆`（实心 `★` 表示已关注），右键菜单同样提供快捷操作；关闭完整窗口即退出看板。
- 最下面左边是今天（本地时间零点起）用掉的 token，中间是各订阅的油表，下面写着还剩百分之几；用完了就写什么时候恢复。窗口窄、放不下全部油表时，按 Claude、Codex、Antigravity 的顺序放。右边的转速表指着现在每分钟用多少：一格一百万，6.5 往上是红区，超过 8 时指针顶在头上，表里的数字照实写。每做完一次请求指针往上跳，没有新请求就慢慢落回来，2 分钟后归零、表暗下去。打开窗口时指针先打到头再落回现在的速度。鼠标停在这里看明细，点今天的 token 或油表打开「用量」页。
- 「用量」页的格子图从周一排到周日，最右边一列是这一周。指着哪一格，下面就换成那一天；点一下，指针移开后也留在那天，点今天那一格回来。
- 「贴纸」页点一张，写出它的名字和一句话；抽到了的可以贴到浮窗上，已经贴着的可以揭下来。

#### 浮窗
- **工具条与状态指示**：从左到右依次为状态图标、今天用掉的 token、剩余额度的油表、现在速度的转速表（鼠标停在这几样上面，看明细、带数字的大表和每一档额度）、[攒着的卡](#3-抽卡和贴纸)、打开完整窗口、只看关注、铃铛。油表只有一块，指着所有订阅里剩得最少的那一档，剩 15% 以内时旁边写出数字。铃铛角标只数最要紧的那一种（等你 > 出错 > 完成未读），颜色说明是哪一种：重点色、红色、绿色。数字位数增多时工具条自动平滑拓宽，不遮挡铃铛。
  - **转圈**：有会话正在运行
  - **工具的标记**：当前空闲，画的是重点色那个工具的
  - **时钟 +「停在 N 分钟前」**：超 1 分钟无新数据（无开着的 Claude 会话在更新，或读取会话列表出错），悬停查看具体原因；这时不写 token 用量，也没有油表和转速表，工具条自适应宽度。有别的工具的会话可以显示时不会这样；停更前在运行的会话不再转圈，换成时钟
- **卡片堆叠与展开**：点铃铛展开叠成一摞，再点收起；点卡片栈展开为最多 6 张的列表（超出折叠为「还有 N 个，打开完整窗口」），点击任意卡片直达该会话。
- **卡片悬停操作**：
  - 左上角 `×`（提醒卡片上的也一样）：把该会话从浮窗移除，之后状态再变也不出卡片、不提醒，重启后仍然有效；在完整窗口右键该会话选「放回浮窗」恢复
  - 右侧 `☆ / ★`：关注或取消关注
  - 右侧 `↩`：打开会话去回复
  - 右侧 `■`：停止当前正在运行的一轮（仅运行中的 Claude 会话可见）
- **局部细腻更新**：内容变化只作用于变动的局部——文字换行、图标淡入淡出、角标轻弹、卡片丝滑挪位，绝不整窗闪烁重画。
- **手势拖拽与三边磁吸**：
  - 工具条和卡片任意位置（含按钮上）按住移动超过阈值即可拖动，松手不误触点击，支持**惯性甩出**与**出屏自动回弹**。
  - 卡片展开或提醒滑落若触及屏幕底边，会自动上移让出空间，收起后回归原位（吸顶边时不挪）。
  - 拖近或甩向屏幕**顶边、左边、右边**自动吸边（顶边近中点自动居中对齐；边界紧邻另一块显示器时不误吸，避免半截露出到副屏）。
  - 吸边后，有会话在等你时小块整个变成重点色，上面写着有几个；工具条与屏幕边之间的缝隙仍属于有效命中区，指针顶着屏幕边缘也不会误收；可沿边拖动，向屏幕内拉动超过 30px 或轻甩即可脱吸，拉不够自动弹回。
  - 右键菜单支持手动切换「吸到屏幕顶边 / 左边 / 右边」与「离开屏幕…边」，以及「退出会话看板」；首次打开默认吸在主屏顶边正中。
- **智能提醒策略**：有会话进入「等你 / 出错 / 完成未读」时铃铛轻摇并滑落单张提醒卡，约 6 秒收回（悬停不收）；多条同时触发只提醒最紧急的一条（等你 > 出错 > 完成）；卡片区已展开、抽到的卡正开着时不弹；正在桌面端查看的会话完成后直接标为已读不打扰。
- **混合 DPI 多屏与记忆**：形态、位置、筛选、显示哪些工具、重点色、移除的会话和抽卡静不静音持久化至 `window.json`（物理像素位置 + DPI 无关尺寸，小屏高缩放时自动收缩至工作区内）；多块不同缩放比例的显示器之间拖动、甩动或修改系统缩放时，窗口实时按所在屏 DPI 重绘，保持抓点与中心不跳动。

### 3. 抽卡和贴纸

- **攒**：所有工具用掉的 token 加在一起，每满 5 亿能抽一张，去掉了不显示的工具也算。攒着的不过期。第一次打开这一版时送 10 张，以前用掉的不补。没攒够时，小卡上的人从窗台后面一行一行露出来，鼠标停在上面写着还差多少；攒够了变成彩色，能抽几张后面就露出几张的边，最多画三张。
- **抽**：点小卡，卡掉到工具条下面。指针移上去变成锤子，点一下砸一下，按住就一直砸；接着点小卡也行。白的一下就碎，彩的要砸四五下。升到红、金、彩以后停手不砸，过两三秒她会自己从里面砸，不管指针还在不在。第一锤碰到玻璃就抽好、存好了，在那以前收回去不花张数，在那以后关掉也不会丢。
- **翻开以后**：可以「再抽一张」「贴到浮窗上」或「收下」，也可以抓住贴纸直接拖到浮窗上。吸在屏幕边上时，指针离开浮窗几秒后自己收下；砸到一半走开的，她自己从里面砸开。
- **声音**：砸、碎、每一档的特效都有声音，卡右下角的喇叭可以静音，下次打开还是静音。系统设置里关了动画效果时直接翻开，也不出声。
- **概率**：白 33%、绿 26%、蓝 19%、紫 12%、红 5.5%、金 3.2%、彩 1.3%。每 10 张里至少有一张紫或更高的，每 60 张里至少有一张彩的。同一档凑够三张重复的，自动换成一张更高档、还没有的。
- **限定**：有五张要先碰上某件事才会出，碰上以后下一张就是它（那一张正好要保底时，再往后一张）：蘑菇（有会话等了你半小时）、猫头鹰（凌晨两点还在用）、章鱼（六个会话一起跑）、油桶（额度只剩一成）、跑车（转速进红区）。
- **贴**：贴在工具条的左头，吸在屏幕左边时换到右头。在工具条上点右键，或者在「贴纸」页里点它，可以揭下来。

### 4. 别的工具

窗口打开时看这台电脑上有哪些工具的会话，不用设置。最近 30 天用过的默认显示，点完整窗口左上角的标记可以勾上或去掉。去掉一个工具后，它的会话、额度和 token 都不再显示，合计里也不算它。

| 工具 | 点一行 | 剩余额度 | token | 认不出来的 |
| :--- | :--- | :--- | :--- | :--- |
| **Claude** | 打开那个会话 | 约 2 分钟读一次 | 有 | |
| **Codex** | 打开那个会话 | Codex 在这台电脑上有新请求时更新 | 有 | 等你批准操作的，显示成运行中 |
| **Antigravity** | 命令行的打开那个会话，桌面版的只能打开程序 | 用过它以后才读，至少隔 2 分钟 | 本机没有记录 | 出错的；它问了什么、答了什么 |
| **OpenCode** | 打开那个会话（桌面版要 2.4.4 以上） | 没有 | 有 | 等你批准操作的，显示成运行中 |
| **T3 Code** | 只能打开程序 | 没有 | 算在它用的那个工具里 | |

- 没装桌面版、只用命令行的，点一行会在那个会话的目录里开一个终端接着用。
- Claude 的会话和剩余额度由插件写给窗口。没装插件时，只数得到 Claude Code 用掉的 token。
- 只列 24 小时内有动静的会话，关注了的不限。停止按钮只有 Claude 的会话有。
- 那个工具的程序开着，会话才算运行中；它没开着，库里还写着运行中的，按停下算。
- T3 Code 默认不显示：它替你开的 Codex、OpenCode 会话，在那两个工具下面已经有了。勾上以后，这些会话只在 T3 Code 这边列一次。
- Antigravity 的 Gemini 模型和别家模型各有一份额度，每份都分 5 小时和一周两档，这里各写现在剩得少的那一档，它恢复了就换成另一档。脚本用 `agy -p` 跑的、T3 Code 里用它跑的，会话不列在这里，但也算用过它，剩余额度会跟着重读。

### 5. 重点色

在等你的会话、铃铛上的角标和左上角的标记用同一种颜色。点完整窗口左上角的标记，或者在浮窗工具条上点右键，再点一个圆点，就换成那个工具的，标记也一起换。

<div align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/full-brand-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset="docs/images/full-brand-light.png" />
    <img src="docs/images/full-brand-light.png" alt="完整窗口左上角的标记和在等你的会话，五种重点色的样子" width="94%" />
  </picture>
  <br />
  <sub>Claude &nbsp;|&nbsp; Codex &nbsp;|&nbsp; Antigravity &nbsp;|&nbsp; OpenCode &nbsp;|&nbsp; T3 Code</sub>
</div>

- Codex 和 T3 Code 的标志只有黑白两色：深色模式用白的，浅色模式用黑的，因为白的在浅色底上看不见。
- 没选过时，用过 Claude 插件的还是 Claude 的颜色，只单独安装的是你最近用过的那个工具的；定下来以后不会自己变。

---

## 工作原理

`session-board` 不启动后台常驻守护服务，也不依赖端口通信，而是由 **Claude 会话插件** 与 **轻量原生 WPF 进程** 通过数据目录里的 JSON 文件协作完成；别的工具的会话由窗口直接从它们存在本机的库里读，所以没有插件，窗口自己也能用。数据目录是 `~/.claude/plugins/data/session-board-session-board/`，单独安装的是 `~/.session-board/`：

```mermaid
flowchart LR
    subgraph Desktop["Claude 桌面端（任意数量的打开会话）"]
        P1["会话插件<br/>hooks/register.tsx"]
        MCP["ccd_session_mgmt<br/>list_sessions / get_usage"]
        P1 -- "有人在看时约 15s / 状态变更即刷<br/>多个会话只由一个去读" --> MCP
    end

    subgraph IPC["数据目录（每个会话只写自己的文件）"]
        B["snapshots/{writer}.json<br/>各写者的会话快照与读取结果"]
        S["stars/{id}.json<br/>每个会话独立的关注状态"]
        PR["peers/{id}.json<br/>实时动态与回复首行"]
        RQ["requests-v2/{session}/{turn}.stop<br/>绑定轮次的停止指令"]
        W["window.json<br/>形态 / 位置 / 筛选 / 显示的工具 / 重点色 / 移除的会话 / 抽卡静音"]
        AL["window.alive<br/>窗口开着的心跳"]
        Q["quota.json<br/>Claude 订阅的剩余额度"]
        UD["usage-days.json<br/>过去每天的 token"]
        CD["cards.json<br/>攒的卡和抽到的贴纸"]
    end

    subgraph Tools["别的工具存在本机的数据（只读）"]
        DB["Codex / Antigravity / OpenCode / T3 Code<br/>会话库、会话记录"]
    end

    subgraph Win["Windows 独立窗口（单实例）"]
        EXE["SessionBoard-{hash}.exe<br/>WPF + Windows.UI.Composition"]
    end

    P1 <-- "写快照 / 用别的会话的快照" --> B
    P1 <-- "读写关注" --> S
    P1 -- "~0.4s 节流写动态" --> PR
    RQ -- "窗口开着时每秒看一次，执行停止" --> P1

    B -- "变更监听 + 兜底校验" --> EXE
    S <-- "双向读写" --> EXE
    PR -- "30s 存活窗口" --> EXE
    EXE -- "写停止请求" --> RQ
    EXE <-- "读写偏好" --> W
    EXE -- "每 10s 改写" --> AL
    P1 -- "窗口开着时约 2 分钟一次" --> Q
    Q --> EXE
    EXE <-- "一天数一次" --> UD
    EXE <-- "抽一张存一次" --> CD
    DB -- "库变了就读" --> EXE
    AL -- "决定读列表的频率" --> P1
```

<details>
<summary><strong>展开查看技术实现细节（文件 IPC、按需编译、玻璃浮窗与合成层转圈）</strong></summary>

<br />

- **多个会话共用一份列表**：每个会话每 15 秒看一次本地快照。最新的快照够新就直接用，不调会话工具；只有读这份列表的会话按时重读，它停更后别的会话再多等 8 秒接手，所以开着几个会话都只有一个在读。跑着本插件的会话完成或等你处理时，自己马上刷新，约 1～2 秒就显示出来，列表平时 15 秒读一次就够；有没跑着本插件的会话在运行，或者有会话刚做完、你还没看时，变化只能从列表里看出来，改成 5 秒读一次。独立窗口和面板都没开、也没有关注的会话时，不读列表，只看窗口开了没有。每次按约 4 万字符的预算决定读几条，不超过引擎另存结果的 5 万字符门槛，不会在会话目录的 `tool-results/` 里留文件。
- **各写各的文件**：每个会话只写自己的 `snapshots/` 和 `peers/` 文件，直接覆盖；读的一方碰上写了一半的，就先用上次读到的，写完再换。关注操作只写该会话在 `stars/` 中的文件，不会整份覆盖其他会话的关注；插件和窗口都会写它，所以先写临时文件再改名替换，文件被占用时短暂重试，同一个会话的关注状态按最后一次成功写入生效。同会话的刷新入口串行执行。会话关掉后快照留在 `snapshots/`，10 分钟没更新、又有别的会话写了新的，就会被删掉。
- **容错与停更诊断**：窗口选取请求开始时间较新的成功列表，避免慢旧请求倒灌；失败记录不能覆盖其他写者的新列表。停更仍按成功取得列表的时间判断，超过 1 分钟无成功更新即提示；点击关注不会推进成功时间或清空读取错误。关注文件暂时读不到时保留上次成功状态，之后重试。
- **实时动态与远程停止**：独立窗口开着时，每个活跃会话独立写入 `peers/<会话 id>.json`（一轮内动态变化约 0.4 秒合并写入一次，没有变化时 15～20 秒续写一次，关闭会话自动删除，窗口只认 30 秒内文件）；窗口没开时不写。停止请求写入 `requests-v2/<会话编码>/<轮次编码>.stop`；独立窗口开着时，目标会话在一轮里每秒检查一次，只有协议、轮次和 10 秒有效期均匹配才中止。下一轮不会消费上一轮的请求。
- **旧数据与升级**：旧 `board.json` 和 `stars.json` 保留为可读取的兼容数据，新关注记录优先于旧关注列表。启用这一版后需重新打开旧 Claude 会话并重新运行 `/session-board-window`，让插件和窗口都使用新协议；混用旧会话时不保证关注双向同步。缺少轮次身份的旧 peer 仍可展示动态，但不提供停止按钮。
- **按需编译与自动热替换**：独立窗口源码位于 `window/`（C# 5 + WPF）。首次打开时，插件调用 Windows 自带 `csc.exe`，引用 `System32\WinMetadata` 并嵌入 `window/app.manifest`（`PerMonitorV2`）、图标 `window/app.ico` 和抽卡用的图与字体，编译生成 `SessionBoard-<源码哈希>.exe` 缓存于数据目录的 `window/` 下。源码未变直接复用，更新后自动重新编译，旧的 exe 会清理掉。单独安装的由 `tools/install.ps1` 编译成 `SessionBoard.exe`。看板只开一个：后打开的编译得更晚，就让正在跑的退出、自己接手；不更晚，就只把正在跑的叫到前台。
- **图标**：README 开头的人物趴在窗台上。`tools/icon/build.js` 把它画成 14 个尺寸，48 像素和更小的，五官按整像素单独画，不是把大图缩小。任务栏来要图标时，窗口按那块屏的缩放比例给正好大小的一张。
- **双层窗口的玻璃浮窗**：Windows 的分层透明窗口拿不到只铺在局部圆角形状下的系统模糊，所以浮窗由两层窗口组成：前面是画着色、细环、高光和文字的分层窗口，正下方是一个用 `Windows.UI.Composition` 宿主背景画刷的模糊层窗口，模糊只铺在每块玻璃的圆角形状下，形状之外点击直接穿透到下面的窗口；拖动时两个窗口在同一次提交里移动。
- **玻璃配方**：从下往上是形状外面的投影、半透明底色、上沿淡出的柔光、点亮时的重点色、跟着指针的高光、内容和一圈 1px 细环（最暗处在纯黑桌面上也看得见），数值都在 `window/Theme.cs`。系统模糊的强度是固定的，清透 / 标准 / 雾面三档的差别在底色的浓淡。弹出菜单底下没有系统模糊，用同样的画法配不透明底色。
- **动画跟得上刷新**：界面在处理器上画，不用显卡（只有浮窗的背景模糊和转圈由系统的合成器画），所以显卡被别的程序占满时也不跟着卡。每块玻璃的投影按大小、圆角和屏幕缩放比例算成一张图，一样大的卡片共用一张，工具条变宽变窄也一直用同一张，动画里每帧只贴图，不实时模糊。在 i7-14700KF 上量，展开收起浮窗时画一帧平均 2 毫秒、最慢 8 毫秒；屏幕缩放 200% 时平均 5 毫秒、最慢 15 毫秒，60 Hz 的屏幕一帧有 16 毫秒。完整窗口里收着的会话趁空闲先排好版，第一次展开时窗口不会卡住。
- **内存占用**：看任务管理器“内存”那一列，独立窗口贴边停着时占 25 MB 左右，展开浮窗、开着完整窗口（「贴纸」页也一样）时占 30～37 MB，拖着改窗口大小时最多 43 MB。抽卡时多占 6～11 MB，屏幕缩放 200% 时多占十几 MB、最高 50 MB；卡收下以后降回来，比抽之前多 1～2 MB。窗口拉到 1400×1000，或者屏幕缩放 150%、200% 时，改大小、切换用量页的几秒里会到 50～58 MB，停下来以后占 35～47 MB。靠的是三处：不用显卡，省掉驱动在进程里占的十来 MB；新对象攒到 1 MB 就回收一次，`.NET` 默认看处理器缓存有多大，实测攒到 6 MB；界面在动时每 3 秒在后台回收一次，停下来以后再完整回收一次。读 Antigravity 额度时要另外运行它的 `agy`，约占 95 MB，几秒后就退出。
- **别的工具的会话从它们自己的库里读**：Codex、Antigravity、OpenCode、T3 Code 都把会话存在本机的 SQLite 库里。窗口用系统自带的 `winsqlite3.dll` 只读打开，每 2 秒看一次库文件变没变，变了就读；没勾上的工具 10 分钟才读一次。不改它们的数据，不读登录信息，也不联网。
- **剩余额度的来路**：Claude 的由会话插件调用桌面端的 `get_usage`，写进 `quota.json`；Codex 每次请求都把剩余额度记在会话记录里，取最新的一条；Antigravity 的在用过它以后，由窗口运行它自己的 `agy usage --json` 得到，联网的是这条命令；运行时给它一个空的用户目录，不然它会把你配置的 MCP 服务也全部开起来。过了恢复的时间就当满的，不等下一次读到。
- **每天的 token 只数一次**：过完的一天数出来就存进 `usage-days.json`，工具以后清掉旧记录也不会跟着少。第一次要数过去一年的，记录多时要几分钟，由另一个只用空闲处理器的进程在后台数，格子图边数边填。
- **token 用量从会话记录里数**：窗口自己读 `~/.claude/projects` 下的会话记录（子代理的也在里面），只取每次请求的用量数字，按请求编号去重：一次请求会写成好几行，分叉会话时旧的行还会原样抄进新文件。启动时从每个文件末尾往回找到今天的开头，两千多个文件一两秒数完；之后靠系统的文件变动通知，只读新增的部分：有请求时每秒读一次，没有请求时等文件有变动再读。这些都在低优先级的后台线程里做，不联网。Codex 读 `~/.codex` 下的会话记录，OpenCode 读它的库，规则一样。
- **抽卡的图和动画**：贴纸、卡面、她和锤子都是像素画，三张 PNG 一共 42 KB，用到时才解开；卡收下、离开「贴纸」页以后图都放掉。特效画在一块 320×215 格的画布上，每格放大成 2×2 贴到窗口里；卡和锤子按透视逐像素算出来，同样不用显卡。每帧只贴画了东西的那一块，和上一帧一样就不重画；144 Hz 的屏幕隔一次刷新画一次，一秒 72 帧。在 i7-14700KF 上量，画一帧平均 3～4 毫秒、最慢 8 毫秒，屏幕缩放 200% 时平均 7 毫秒、最慢 13 毫秒，只有每次启动以后点的第一下会多等 50 毫秒左右。抽一张从点下到特效放完一共用 0.6～2.3 秒处理器时间，越稀有的越久，200% 时 1.5～4.1 秒。没在抽的时候没有动画，也不多开定时器。「贴纸」页一有空画一张，40 张不会一起画，窗口不会卡住。
- **抽卡的声音**：没有声音文件，砸玻璃、碎开和每一档的音效都是现算的，通过系统的 WASAPI 播放。有声音才打开播放设备，静了两秒多就还回去，不然电脑不会自动睡眠；静音时、系统关了动画效果时都不打开。
- **转速表的走法**：速度按最近 2 分钟的请求算，刚做完的算得最重，匀着减到零，所以指针只在有新请求时往上跳，不会突然往下掉。指针由弹簧带动，到位时略微过冲；挪动不到半个像素的变化先攒着，不为它重画。系统关闭动画时直接到位。
- **零重绘合成层转圈**：运行中的转圈动画直接托管在顶层 `Windows.UI.Composition` 合成层，由 Windows 系统合成器独立驱动旋转，有会话运行时 WPF 主线程无需每帧重绘。

文件归属、时间字段和两端编码的约定见 [IPC 协议说明](docs/IPC.md)。

</details>

---

## 系统要求与优雅降级

| 环境条件 | 实际表现 |
| :--- | :--- |
| **Windows 11**（推荐） | 完整体验：系统圆角窗口 + 浮窗背景模糊 + 合成层独立转圈 + `PerMonitorV2` 多屏高清 |
| **Windows 10** | 完整窗口是直角；系统不支持宿主背景模糊时，浮窗玻璃换成不透明底色，其余外观和全部交互照常 |
| **系统关闭「透明效果」或合成层不可用** | 浮窗玻璃换成不透明底色，转圈回退由 WPF 绘制，原因记录于数据目录的 `window/window.log` |
| **系统不会解 zstd 压缩**（较早的 Windows） | 每日用量图上不算 Codex 已经压缩起来的旧记录，其余照常 |
| **运行时依赖** | 仅需 Windows 系统自带的 **.NET Framework 4.x**，无需安装额外软件 |

---

## 已知限制

- **依赖桌面端内部工具**：Claude 的会话列表取自 Claude 桌面端的内部工具 `ccd_session_mgmt`，它没有公开、稳定的接口约定。桌面端更新后，看板可能读不到数据或显示不全，需要等插件跟进。
- **会话条数上限**：数据来源于 Claude 桌面端内置工具 `ccd_session_mgmt` 的 `list_sessions`。引擎会把超过 5 万字符的工具结果另存到会话目录的 `tool-results/` 且不清理，所以插件每次只读约 4 万字符以内的条数（按上次每条的平均长度算，通常是最近活动的 50～60 个未归档会话，最多 100 个），更早的会话不会出现在看板上；若引擎把结果换成一句说明，插件会把条数减半重试（最少 12 条），之后不再超过这个条数。
- **Claude 的会话仅限桌面应用**：终端版 Claude Code 不提供该会话管理工具，插件在连续 3 次读取不到后不再读，只显示桌面会话写好的快照；桌面端偶发读取失败时会持续重试并在面板标明原因。
- **相对时间口径**：「等了多久」「多久以前」依据会话最后活动时间计算，而非进入当前状态的精确时刻。
- **token 用量的口径**：是缓存读取、缓存写入、输出、输入四项之和，通常九成以上是缓存读取，它的单价比另外几项低得多，所以不能按这个数估算费用。只数这台电脑上 Claude Code、Codex、OpenCode 留下的会话记录，别的设备和网页聊天不算，Antigravity 没有把 token 记在本机；今天的记录删掉以后，重新打开窗口就不再算它。
- **每日用量图能往前看多久**：第一次打开时，只数得到还留着的记录，工具已经清掉的补不回来。
- **贴纸只存在这台电脑上**：攒的卡和抽到的贴纸在数据目录的 `cards.json` 里。数据目录是插件的那一个时，卸载插件会把它整个删掉，想留着就在卸载时加上 `--keep-data`；单独安装的在 `~/.session-board/`，卸载插件不会动它。
- **开着「智能应用控制」的电脑用不了**：Windows 11 的这个功能[会拦下没有签名的程序](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions)，窗口是在你电脑上现编译的，没有签名，也没有单独放行的办法。
- **别的工具的数据格式**：各家的会话库和记录都没有公开、稳定的格式约定，它们改了格式这里要跟着改。读不出来时，那个工具的会话会从看板上消失，原因写在数据目录的 `window/window.log`，其他工具不受影响。只认默认的位置（`~/.codex`、`~/.gemini`、`~/.local/share/opencode`、`~/.t3`），用 `CODEX_HOME` 之类的环境变量改过位置的认不到。
- **从 0.2.32 及更早版本更新**：重新打开一个 Claude 会话以后，Claude 的油表才会出来，因为额度由新版插件读。
- **升级后的会话和窗口**：从 0.2.20 及更早版本更新后，需重新打开旧 Claude 会话，并重新运行 `/session-board-window`，才能使用新的关注同步和轮次停止协议。旧数据仍可读取；旧 peer 没有目标轮次时不显示 `■` 停止按钮。
- **从 0.2.22 及更早版本更新**：需重新运行 `/session-board-window` 换上新窗口：旧窗口不写 `window.alive`，新插件会当窗口没开，列表最多 2 分钟才更新。还开着的旧会话仍按旧方式每 10 秒读一次完整列表并在 `tool-results/` 留文件，重新打开这些会话后才停止。

---

## 开发指南

### 目录结构

```text
session-board/
├── .claude-plugin/          # 插件清单 (plugin.json) 与本地市场配置 (marketplace.json)
├── hooks/                   # Claude 插件主逻辑 (register.tsx) 与钩子入口 (hooks.json)
├── window/                  # Windows 独立窗口与浮窗源码 (C# 5 / WPF / Composition)
│   ├── App.cs               # 入口、单实例控制、控制器与 --render 离屏渲染
│   ├── Board.cs             # 原子 JSON 读写、文件监听与 peers/requests 同步
│   ├── Storage.cs           # 用系统自带的 DLL 读 SQLite 库、解 zstd
│   ├── Tools.cs             # 读 Codex、Antigravity、OpenCode、T3 Code 的会话，打开它们
│   ├── Usage.cs             # 从会话记录里数今天的 token 用量和当前速度
│   ├── History.cs           # 过去每天的 token：在单独的进程里数，存进 usage-days.json
│   ├── Quota.cs             # 各订阅的剩余额度
│   ├── Tach.cs              # 转速表、油表，和它们的提示框
│   ├── IslandWindow.cs      # 浮窗、弹簧动效、惯性拖拽与三边磁吸
│   ├── Glass.cs             # 玻璃面与浮窗背后的模糊层窗口
│   ├── MainWindow.cs        # 完整窗口
│   ├── UsagePage.cs         # 用量页和每日用量图
│   ├── Cards.cs             # 攒卡和抽卡的规则、全部贴纸，存进 cards.json
│   ├── CardArt.cs           # 把像素画按屏幕缩放画成卡和贴纸
│   ├── CardStage.cs         # 工具条上的小卡、贴着的贴纸，和抽卡那一层：按钮、指针、每一帧
│   ├── CardFace.cs          # 卡的正反面和锤子，按透视画出来
│   ├── Smash.cs / SmashPaint.cs  # 砸窗抽卡的玩法，和它的特效
│   ├── Pixels.cs / Bits.cs  # 特效用的像素画布和各种颗粒
│   ├── Sound.cs             # 抽卡的声音：现算现放，没有声音文件
│   ├── StickerPage.cs       # 贴纸页
│   ├── Composition.cs       # Windows.UI.Composition 合成层转圈
│   ├── Theme.cs             # 浅/深色配色与玻璃配方
│   ├── Native.cs / Ui.cs    # Win32 / DWM 互操作与通用 UI 组件
│   ├── app.ico              # 窗口程序的图标
│   ├── stickers.png / cards.png / smash.png  # 40 张贴纸、各档卡面、她和锤子的像素画
│   ├── names.ttf            # 卡上名字用的字体：站酷庆科黄油体，只留用到的字，许可见 names-OFL.txt
│   └── app.manifest         # PerMonitorV2 多显示器高分屏清单
├── tests/                   # 插件、真实文件 IPC、别的工具的会话与额度、token 用量、窗口按钮与脚本安全回归
├── install.cmd              # 不用 Claude 时双击它安装，调用 tools/install.ps1
├── tools/                   # 安全检查入口、编译和单独安装的脚本、构建号计算
│   ├── icon/                # 图标的矢量图 (character.svg) 和出图脚本 (build.js)
│   └── demo/                # 模拟数据 (data.js)、README 截图 (screenshots.ps1) 与演示动图录制 (record.ps1)
├── types/                   # TypeScript 类型定义 (index.d.ts)
└── docs/images/             # README 展示图与矢量图标
```

### 常用开发命令

改完代码先运行安全检查。检查使用本次运行独立的输出目录，不启动看板，不替换正在使用的窗口，也不写真实插件数据：

```powershell
# 校验插件、运行回归测试并实际编译 Windows 窗口
.\tools\check.ps1

# 用另一个版本的 Claude 检查，例如桌面端内置的那个
.\tools\check.ps1 -ClaudeExe 'C:\path\to\claude.exe'
```

各阶段会显示结果和耗时；失败时给出日志位置并以非零退出。日志与编译产物位于 `artifacts/check/` 下的本次运行目录。检查开头会列出所用的 Claude、Node.js 和 PowerShell 版本，Node.js 要 22.13 以上，Windows 自带的 PowerShell 5.1 就能运行。含中文的 `.ps1` 必须存成带 BOM 的 UTF-8，否则 5.1 会报语法错误。桌面端内置版本通常位于 `%LOCALAPPDATA%\Claude-Data\<账号目录>\claude-code\<版本>\`。

也可以单独运行已有命令：

```powershell
# 校验插件清单与钩子模块
claude plugin validate .

# 只运行插件行为测试
claude plugin test .

# 只编译到指定位置，不启动窗口
.\tools\build-window.ps1 -Out .\artifacts\manual\SessionBoard.exe

# 确实需要替换正在使用的窗口时才运行：默认输出到真实的数据目录
.\tools\build-window.ps1 -Launch

# 单独安装到开始菜单，和双击 install.cmd 一样
.\tools\install.ps1

# 改了 tools\icon\ 里的图以后，重新生成 window\app.ico（用系统自带的 Edge 画）
node .\tools\icon\build.js
```

### 离屏渲染自查

窗口程序内置 `--render` 离屏渲染模式，无需打开窗口即可在模拟的桌面上输出高分屏 PNG，方便做视觉回归检查：

```powershell
SessionBoard.exe --render out.png --data <数据目录> --mode full|island `
  [--theme dark] [--brand claude|codex|antigravity|opencode|t3] `
  [--island toolbar|open|spread|hover|alert|card-<贴纸>|docked|docked-left|docked-right] `
  [--view starred|usage|stickers] [--pick <贴纸>] [--idle-open] [--scale 2] [--width 380] [--height 440] `
  [--projects <会话记录目录>] [--home <用户目录>]
```

`docked`、`docked-left`、`docked-right` 是吸在边上收着的样子，后面接 `-` 和别的状态是展开以后的，例如 `docked-left-open`。`--pick` 是贴纸页里点开哪一张。贴纸用 `window/Cards.cs` 里的英文名，例如 `duck`。

`--home` 是找别的工具的数据用的用户目录。离屏渲染时不给就用 `<数据目录>\home`，不会读你自己的。

### 重新生成 README 截图与动图

`tools/demo/data.js` 生成一组虚构的数据：Claude 的会话和额度按插件写给窗口的格式写，攒的卡和贴纸按窗口自己存的格式写，Codex、OpenCode、Antigravity 的按它们自己的格式写进一个假的用户目录 `home/`。只写进临时目录，不碰真实数据。界面改动后用它重出 `docs/images/` 下的图（需要 Node.js 22.13 以上；动图还需要带 `gdigrab` 的 ffmpeg）：

截图和录屏每次使用独立临时目录，编译失败就停止。单独调用 `data.js` 时，目标必须是新目录、空目录，或由它创建并带 `.session-board-demo` 标记的目录；已有非空无标记目录不会被覆盖，真实的 Claude 配置目录和 `~/.session-board` 也不能作为目标。如果手动在演示窗口关注或停止会话，产生了新协议记录，下次生成场景需换一个新目录，工具不会删除这些记录。

```powershell
# 浅色、深色各一套静态截图（离屏渲染并拼图）
.\tools\demo\screenshots.ps1

# 浮窗演示动图：启动真实窗口、铺假壁纸、脚本驱动鼠标并录屏。录制约 20 秒，期间不要动鼠标
.\tools\demo\record.ps1 -Theme light
.\tools\demo\record.ps1 -Theme dark
```

### 从源码安装

仓库本身就是一个插件市场（`.claude-plugin/marketplace.json`，插件来源是 `./`）。克隆后用源码目录的绝对路径代替 GitHub 地址添加：

```powershell
git clone https://github.com/ROTl24/session-board.git
claude plugin marketplace add <源码目录的绝对路径>
claude plugin install session-board@session-board
```

两种来源的市场同名（`session-board`）。已经从 GitHub 添加过的，先运行 `claude plugin marketplace remove session-board`。

> [!WARNING]
> **请勿使用 Windows 目录联接（junction）将本仓库挂入其他插件市场目录。**
> Claude 引擎会将联接解析为真实路径，若发现钩子文件不在目标市场目录内会拒绝加载插件，导致所有会话停止写入看板数据。

### 本地修改后更新已安装插件

会话实际加载的是安装时复制到 `~/.claude/plugins/cache/session-board/session-board/<版本>/` 的副本（含工作区未提交改动）。修改源码后请：

1. 将 `.claude-plugin/plugin.json` 中的 `version` 递增（版本号不变时更新命令不会重新复制）；
2. 执行市场与插件更新：
   ```bash
   claude plugin marketplace update session-board
   claude plugin update session-board@session-board
   ```
3. 新开或重新打开 Claude 会话即可启用最新代码。

---

## 友情链接

- [LINUX DO](https://linux.do/)

---

## 声明

本项目是个人开发的第三方插件，不是 Anthropic 官方产品，与 Anthropic 没有关联，也未经其认可。Claude 是 Anthropic 的商标。Codex、Antigravity、OpenCode、T3 Code 的名称、标记和颜色属于各自的所有者，这里只用来标明会话来自哪个工具，和让你把重点色换成常用的那个。
