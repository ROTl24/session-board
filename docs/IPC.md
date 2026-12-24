# 插件与窗口怎样交换状态

修改同步逻辑时，先确认谁拥有目标文件。插件不再共同覆盖一份会话列表，也不再整份重写关注列表。所有时间字段的单位都是 Unix 毫秒。

## 文件的写入者与含义

| 文件 | 写入者 | 读取规则 |
|---|---|---|
| `snapshots/<writer>.json` | 对应 Claude 会话的插件 | 一个会话固定一个文件；窗口在各写者的成功列表中选择较新的请求 |
| `stars/<id>.json` | 插件或原生窗口 | 只表示这个 ID 的目标关注状态；不同 ID 不互相覆盖，同 ID 最后成功替换生效 |
| `peers/<旧文件键>.json` | 对应会话的插件 | 最新活动（停下来问人时是它问的问题）、回复首行（新一轮开始时清空）与轮次身份；只在窗口开着时写，至少每 10 秒续写；30 秒内的记录才视为存活 |
| `requests-v2/<session>/<turn>.stop` | 原生窗口 | 只由指定会话的指定轮次消费 |
| `board.json`、`stars.json` | 旧版兼容输入 | 新版继续读取，但不再用它们发布新列表或新关注操作 |
| `window.json` | 原生窗口 | 窗口位置、形态、看哪一页（`view`：`all`、`starred`、`usage`）、用户勾过或去掉过的工具（`tools`，如 `{"t3":true,"codex":false}`，没动过的不写），以及从浮窗移除的会话 ID（`islandHidden`）；与列表成功时间无关 |
| `quota.json` | 会话插件 | Claude 订阅的剩余额度，见[额度](#剩余额度) |
| `quota-antigravity.json` | 原生窗口 | `agy usage --json` 上一次成功的输出，原样存着；文件的修改时间就是读到的时间 |
| `usage-days.json` | 原生窗口另开的 `--count-days` 进程 | 过完的每一天各工具用掉的 token，见[每天的用量](#每天的用量只数一次) |
| `window.alive` | 原生窗口 | 窗口开着时每 10 秒改写，退出时删除；插件只看修改时间，30 秒内改过算窗口开着。不是 `.json`，不触发窗口自己的文件监视 |

`writer` 来自 `CLAUDE_CODE_SESSION_ID`，不是会话管理工具返回的会话 ID。请求目录中的 `session` 则来自 peer 的 `id`，必须与会话管理工具的 ID 一致。

除兼容保留的 peer 文件键外，新路径使用两端相同的 `identityKey` / `IdentityKey`：添加 `id-` 前缀，保留小写 ASCII 字母、数字、`-`，其他 UTF-16 单元写成 `_` 加四位小写十六进制。大写字母也转义，避免 Windows 大小写不敏感造成碰撞；原下划线编码为 `_005f`，不能与转义序列混淆。文件名不使用会被宿主 Windows 短文件名防护拒绝的 `~`。

## 成功时间不能被关注或失败操作推进

快照类型见 [`WriterSnapshot`](../types/index.d.ts)。新快照的 `version` 为 2：

- `requestedAt`：最近一次成功请求的开始时间，只用于多写者排序，防止慢旧请求晚返回后覆盖新请求。
- `writtenAt`：该请求成功完成、取得列表的时间；窗口据此判断是否停更。它不是文件修改时间。
- `checkedAt`：最近一次查询完成的时间。成功时等于 `writtenAt`；失败只推进 `checkedAt` 并更新 `error`，保留成功列表及其两个时间。
- `listLimit`（可选）：写者按结果长度算出的、下次读 `list_sessions` 的条数。窗口不用它；0.2.23 及更早的写者没有。

窗口按 `requestedAt` 降序选择；同值时按来源文件名的 ordinal 升序固定选择。旧快照没有 `requestedAt` 时使用其 `writtenAt`。失败信息只在其 `checkedAt` 距已选成功时间至少 20 秒时附到列表上，不替换列表或成功时间。

同一插件的所有刷新入口进入同一串行队列。每个写者只覆盖自己的固定文件。

会话结束后保留自己的最后快照，这样所有会话都关掉后窗口仍有数据。清理由之后的写者负责：插件每次加载后第一次写成自己的快照时，删掉 `snapshots/` 里修改时间早于一天前的文件，包括中断写入留下的临时文件。正在读列表的写者每次都重写自己的文件，不会被删；读取会话列表失败时不清理，因为旧快照可能是窗口唯一能用的数据。

## 谁去读会话列表

每次调用会话工具都会在调用方的会话记录里留一条数据流记录，超过 50,000 字符的结果还会被引擎另存到该会话的 `tool-results/` 且不清理。所以插件尽量少调、每次少读：

- 每个会话每 5 秒看一次 `snapshots/`，按上面的规则选出最新的成功列表；它比本会话正在用的新，就直接用它（包括关注提醒），不调会话工具。各文件按修改时间和大小缓存，只重读变了的。
- 列表允许多旧：窗口开着（`window.alive`）或本会话的看板面板摆着时，最新列表里有会话在运行就是 5 秒，否则 15 秒；都没开但有关注的会话时 2 分钟；都没有时不读。检查 5 秒一次，离到时间不到半格（2.5 秒）也算到。
- 最新列表是本会话读的，满上述时间就重读；是别的会话读的，要再多等 8 秒，这样平时只有一个会话在读，它关掉后别的会话接手。读失败后同样隔满上述时间再试。
- 本会话状态变化（`session.state`）后 1.5 秒，有人用得上就马上读一次，不等间隔，所以跑着本插件的会话完成或等你处理时约 1～2 秒就能反映出来。运行中按 5 秒读，是给插件没加载的会话（插件停用期间开的、别处的）用的。面板的刷新按钮和 `/session-board` 也直接读。
- `list_sessions` 不含调用方，调用方那一行用 `get_session("self")` 单独读：60 秒内读过且本会话状态没变就用上次的。
- 每次读多少条按上次结果每条的平均长度算，使结果不超过 40,000 字符（最少 12、最多 100 条）。本会话还没读过时照最新快照的 `listLimit` 读，没有时从 40 条起。引擎把结果换成一句说明（不是 JSON）时减半重读，并以减半后的条数为上限。

只有去读的会话写自己的快照；一直用别人列表的会话不写，它们留下的旧快照满一天后按下面的规则删掉。

## 关注是单 ID 的目标状态

新关注文件内容为 `{ "version": 1, "id": "…", "starred": true }`，取消关注写 `false`，不能删除该文件来表示取消，否则旧基线会把关注恢复回来。

存在旧 `stars.json` 时以它作基线；不存在时，插件以空列表作基线，窗口还兼容快照中的 `starred` 字段。最后应用 `stars/` 中的逐 ID 覆盖记录。

文件临时打不开或解析失败时，读者保留上一次成功状态；读取成功之后才更新缓存版本。关注操作不写会话快照。一次写操作使用独立临时文件，再原子替换目标；原子替换只保证不读到半份内容，跨写者互不覆盖由文件归属保证。

## 停止指令只能中止指定轮次

peer 的 `version` 为 2，运行时提供 `turnId`，空闲时为 `null`。旧 peer 仍可显示活动，但没有安全停止能力。

停止请求内容为 `{ "version": 2, "turnId": "…", "at": 0 }`，`at` 实际写点击时的时间。消费条件同时满足：

1. 文件属于当前会话、当前轮次的专属路径。
2. 内容版本与 `turnId` 匹配；`at` 是有限数值，且请求年龄在 0–10,000 毫秒内。
3. 异步读取完成后，当前轮次仍是同一轮。

消费方只删除自己读取的轮次文件。即使旧请求处理期间开始新一轮，也不能删除新轮次的请求。旧 `requests/` 路径不再执行。

## token 用量不经过插件

今天的 token 用量和速度由窗口自己从各工具存在本机的记录里数，插件不参与，数据停更时也照常更新。窗口只读不写，写坏的行跳过。每个工具一份 `UsageSource`（`window/Usage.cs`），各自给出一条条请求的时间、编号和四项用量；合计、速度和每日用量图只用这些，不管是哪个工具的。

各家都没有公开的格式约定。它们改了格式时，先看对应那一份的 `Parse`（OpenCode 是 `Requests`）。

### Claude

记录在 `<Claude 配置目录>/projects` 下（从插件数据目录往上三层算出来，测试和截图用 `--projects` 指到别处），一个会话一个 `.jsonl`，子代理的在 `<会话>/subagents/` 里。用到的字段只有这些：

- `type` 是 `assistant`；`timestamp` 是带 `Z` 的世界时间，换成本地时间后按零点分天。
- `message.id` 是请求编号。同一次请求有几块内容就写几行，分叉、续接会话时旧的行原样抄进新文件，都只算一次。
- `message.usage` 里的 `input_tokens`、`cache_creation_input_tokens`、`cache_read_input_tokens`、`output_tokens`。分叉出去的子代理抄走的行可能还没写完，`output_tokens` 偏小，同一次请求取最大的。

记录只往后追加、时间只增不减：每个文件记着读到哪里，只读新增的部分；最后一行没写完时等下一次。Codex 的文件也这样读。

### Codex

记录是 `~/.codex/sessions/` 下的 `rollout-<建好的时间>-<会话 id>.jsonl`，归档的在 `archived_sessions/`，旧的会压缩成 `.jsonl.zst`（只有数过去的日子时读，用系统自带的 `archiveint.dll` 解开）。用量有两种写法：

- 新的一行 `type` 是 `token_usage_record`：`payload.response_id` 是请求编号，`payload.usage` 是这次的用量。
- 旧的一行 `payload.type` 是 `token_count`：`info.last_token_usage` 是这次的用量，`info.total_token_usage` 是会话的累计。没有请求编号，用文件名加累计数代替，累计没变就是同一次。分叉会话时抄来的旧行都挤在文件刚建好的两秒内，不算。
- 新版本两种都写，所以一个文件里出现过新的以后，不再看旧的。
- `input_tokens` 里含 `cached_input_tokens` 和 `cache_write_input_tokens`，要减掉。

### OpenCode

记录是 `~/.local/share/opencode/opencode.db` 的 `session_message` 表，`type` 为 `assistant` 或 `compaction` 的一行是一次请求。用量在 `data.tokens`（`input`、`output`、`reasoning`、`cache.read`、`cache.write`，`reasoning` 算进输出），做完时才写上，所以还没做完的请求下次从它那里重新看。按 `data.time.completed` 算是哪一天的。

### 每天的用量只数一次

`usage-days.json` 的内容是 `{"version":1,"claude":{"through":"2026-12-23","days":{"2026-12-23":1234}},"codex":{…}}`，日期都是本地时间。`through` 是数完到哪一天（含）；比它晚的日子是正在数、还没数完的，下次从 `through` 的后一天重新数。

- 过完的一天数完以后不再变，工具清理了旧记录也不改。今天的不存，用上面的实时合计。
- 有过完的日子还没数时，窗口用 `--count-days` 另开一个自己的进程去数，最早数到 53 周前。第一次可能要读几十 GB 记录，所以这个进程只用空闲的处理器，每 2 秒存一次数到一半的，数完就退出；窗口退出时结束它。没数完就退出的，1 小时后再开一次。
- 请求编号只在同一次数的过程里去重。后来抄进新文件的旧行时间不变，落在已经数完的日子里，不会再数一遍。

## 剩余额度

三家来路不同（`window/Quota.cs`），界面都按“剩下百分之几、什么时候恢复”显示。过了恢复的时间就当满的，不等下一次读到。

- **Claude**：插件调用桌面端的 `get_usage`，写进 `quota.json`：`{"version":1,"at":…,"windows":[{"label":"5-hour limit","percentUsed":16,"resetsAt":"…Z"}]}`，类型见 [`QuotaFile`](../types/index.d.ts)。只有刚自己读过会话列表的那个会话去读，所以平时只有一个会话在读；窗口没开着、或者文件 2 分钟内改过就不读。这次没拿到时留着上次的；按量付费、没有额度时 `windows` 是空的，窗口不显示油表。
- **Codex**：每次请求的 `token_count` 行里带着 `rate_limits`（`primary`、`secondary` 各有 `used_percent`、`window_minutes`、`resets_at`），数用量时顺便取时间最新的一条。今天还没有请求时，从最近改过的 5 个文件末尾找。
- **Antigravity**：窗口运行 `~/AppData/Local/agy/bin/agy.exe usage --json`。它要联网，一次好几秒，所以上次读过以后又用了 Antigravity 才再读，而且至少隔 10 分钟，超过 60 秒就不等了。Gemini 的模型和别家的模型各有一份额度，每份分 5 小时和一周两档，窗口各取剩得少的一档。

## 其他工具的会话

Codex、Antigravity、OpenCode、T3 Code 的会话不经过插件：窗口用系统自带的 `winsqlite3.dll` 只读打开它们自己的库（`window/Tools.cs`）。都从用户目录往下找，测试和截图用 `--home` 指到别处；离屏渲染没给 `--home` 时用 `<数据目录>/home`，不读用户自己的。

| 工具 | 读什么 |
|---|---|
| Codex | `~/.codex/state_<n>.sqlite` 的 `threads`；`thread_history_<n>.sqlite` 的 `thread_turns`、`thread_items`；`.codex-global-state.sqlite` 里桌面版记着的未读。升级后 `<n>` 会变，取最大的 |
| Antigravity | `~/.gemini/antigravity/`（桌面版）和 `~/.gemini/antigravity-cli/`（命令行）的 `conversation_summaries.db`；桌面版的 `annotations/<id>.pbtxt` 里有上次打开看的时间；命令行的 `history.jsonl` 里有亲手输入的时间，对不上的是脚本用 `agy -p` 跑的，不列 |
| OpenCode | `~/.local/share/opencode/opencode.db` 的 `session_v2`、`session_message`、`session_part` |
| T3 Code | `~/.t3/userdata/statev2.sqlite`。它替用户开着别的工具，同一个会话在底层工具那边也有一份：两边都显示时只留它这边的 |

- 会话 ID 前面加上工具名：`codex:`、`antigravity:`、`opencode:`、`t3:`。关注和从浮窗移除都用这个 ID，写法和 Claude 的会话一样；插件的会话列表里没有它们，只关注了这些会话时，插件不会为此去读会话列表。
- 每 2 秒看一次库和它的 `-wal` 的修改时间、大小，变了就重读；没变也每半分钟重读一次，因为“还在不在运行”和“24 小时内”会随时间变。
- 每个工具最多列 100 个 24 小时内有动静的会话，关注了的不限时间。
- 库里写着运行中还不够：1 小时内有动静、而且那个工具的程序在这一轮开始之前就开着，才算运行中，不然算停下。程序被强行关掉时，库里的状态会一直停在运行中。
- 读失败时，上次读到的最多再留 1 分钟，原因写进 `window/window.log`，同一个原因只写一次；别的工具照常读。
- 30 天内用过的工具默认显示；T3 Code 默认不显示。用户在菜单里选过的以 `window.json` 的 `tools` 为准。去掉了的工具，它的会话、额度和 token 都不显示。

点一行时启动什么在 `Tools.Opener`：Codex 用 `codex://threads/<id>`，OpenCode 用 `opencode://session/<id>`，系统里没登记这两种链接时，在会话的目录里开终端运行 `codex resume <id>`、`opencode --session <id>`；Antigravity 命令行的会话用 `agy --conversation <id>`；Antigravity 桌面版和 T3 Code 没有直达会话的办法，只启动程序。ID 里有别的字符（不是字母、数字、`-`、`_`）时不打开。

## 升级与回归入口

启用新版时需要重新打开旧 Claude 会话，并重新运行 `/session-board-window`：旧窗口只读 `board.json`，新版插件不再写它。旧数据仍可读取，但已被新记录覆盖的关注 ID 不再接受旧整表写入作为最高优先级；不保证新旧运行会话之间的关注双向同步。

运行 `tools/check.ps1` 检查插件行为、真实 Windows 文件 IPC、token 用量统计、别的工具的会话与额度、实际 WPF 按钮路由和脚本安全。修改两端编码、版本或停止路径时，同步修改共享契约夹具及两端回归，不要仅调整一端的期望值。
