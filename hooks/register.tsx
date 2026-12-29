import { atom, read, update } from 'claude-code'
import type {
  EngineInterface,
  McpToolResult,
  ProcessRunResult,
  Register,
  Timer,
} from 'claude-code'

import type {
  BoardData,
  BoardFilter,
  BoardGroup,
  BoardRow,
  PeerSnapshot,
  QuotaFile,
  QuotaWindow,
  SessionMark,
  WriterSnapshot,
} from '../types'

const PANE = 'session-board'
const TITLE = '会话看板'
const COMMAND = 'session-board'
const WINDOW_COMMAND = 'session-board-window'
/** 桌面应用的会话管理 MCP 服务；终端里的 Claude Code 没有它。 */
const SERVER = 'ccd_session_mgmt'
/**
 * 引擎会把超过 50,000 字符的 MCP 结果另存一份到会话的 tool-results/ 目录，并且不清理；
 * 一条会话约 700 字符，所以每次只按这个预算读条数，下次的条数按上次每条的平均长度算。
 */
const RESULT_BUDGET = 40_000
/** 第一次读多少个：每条按 1,000 字符的上限估也不超过预算。 */
const FIRST_LIST_LIMIT = 40
const MAX_LIST_LIMIT = 100
/** 引擎把太长的结果换成一句说明时，按减半重读，最少读这么多个。 */
const MIN_LIST_LIMIT = 12
/**
 * 每个会话最多隔这么久看一次本地文件，决定要不要读会话列表，并给自己的 peers 文件续上。只读文件，不调会话工具；
 * 会话工具的每次调用都会在会话记录里留一条数据流记录。
 */
const TICK_MS = 15_000
/** 本会话的看板面板摆着时隔这么久看一次，别的会话读到的新列表很快就换上。 */
const PANE_TICK_MS = 5_000
const FIRST_TICK_MS = 1_500
/**
 * 有人在看（本会话的看板面板摆着，或独立窗口开着）时，会话列表最多这么旧。
 * 跑着本插件的会话状态一变会自己马上刷新；有变化只能从列表里看出来时用 BUSY_FRESH_MS，见 freshnessOf。
 */
const BUSY_FRESH_MS = 5_000
const FRESH_MS = 15_000
/** 会话做完以后这么久以内，算刚做完。 */
const JUST_DONE_MS = 120_000
/** 没人在看、只为关注提醒读时，最多这么旧；没有关注的会话时不读。 */
const IDLE_FRESH_MS = 120_000
/** 最新的列表是别的会话读的：再多等这么久还没更新，才由本会话接手（那个会话可能已经关了）。 */
const TAKEOVER_MS = 8_000
/** 本会话自己那一行（get_session "self"）最多隔这么久重读；本会话状态变了会提前重读。 */
const SELF_REFRESH_MS = 60_000
/** 独立窗口开着时，隔这么久读一次 Claude 订阅的剩余额度，写进 quota.json 给它用。 */
const QUOTA_FRESH_MS = 120_000
const QUOTA_NAME = 'quota'
/** 独立窗口开着时每 10 秒改一次这个文件的修改时间。 */
const WINDOW_ALIVE = 'window.alive'
const WINDOW_ALIVE_MS = 30_000
/** peers 文件这么久没重写，窗口就当那个会话不在了。 */
const PEER_ALIVE_MS = 30_000
/** 窗口开着时，自己的 peers 文件等到下一次看就会超过这么久没写的，现在就重写一次。 */
const PEER_HEARTBEAT_MS = 20_000
/** 本会话状态变了以后等这么久再刷新，让应用先更新侧边栏标记。 */
const STATE_SETTLE_MS = 1_500
/** 不在桌面应用、从未成功读到会话列表时，连续失败这么多次就不再读（例如在终端会话里）。 */
const GIVE_UP_AFTER = 3
const RECENT_MS = 24 * 60 * 60 * 1000
const MAX_PER_GROUP = 40
/** stars/<ID>.json 是单 ID 覆盖状态；旧 stars.json 保留为兼容基线。 */
const STARS_NAME = 'stars'
/** 每个会话把自己读到的列表写到 snapshots/<写者>.json（WriterSnapshot）。 */
const SNAPSHOTS_DIR = 'snapshots'
/** 每个会话把自己的实时动态写到 peers/<会话 id>.json（PeerSnapshot）。 */
const PEERS_DIR = 'peers'
/**
 * 这么久没动过的文件可以删。快照只有最新的一份有用，留着旧的，每个会话每次列目录都要多花时间；
 * peers 文件一天没动，写它的会话早已关掉。
 */
const KEEP_MS = { [SNAPSHOTS_DIR]: 10 * 60_000, [PEERS_DIR]: 24 * 60 * 60_000 }
/** 写自己的快照时，隔这么久清一次上面这些文件。 */
const PRUNE_MS = 10 * 60_000
/** 请求按会话与轮次分文件，旧轮次消费者只能删除自己的请求。 */
const REQUESTS_DIR = 'requests-v2'
/** 动态变了以后最多等这么久写一次 peers 文件，连续调用工具时合并成一次。 */
const PUBLISH_MS = 400
/** 窗口开着、本会话有一轮在跑时，隔这么久看一次有没有停止请求。 */
const STOP_POLL_MS = 1_000
/** 停止请求放了这么久还没被取走就作废，免得停掉请求之后才开始的一轮。 */
const STOP_FRESH_MS = 10_000
const ACTIVITY_MAX = 80
/** 用系统默认程序打开 claude:// 链接：Windows、macOS、Linux 各一个。 */
const OPENERS = ['explorer.exe', 'open', 'xdg-open'] as const
/** 独立窗口的 C# 源文件，在插件的 window/ 目录下，打开窗口时用 .NET Framework 4 自带的 csc.exe 编译。 */
const WINDOW_SOURCES = [
  'App.cs',
  'Board.cs',
  'Storage.cs',
  'Tools.cs',
  'Usage.cs',
  'History.cs',
  'Quota.cs',
  'Tach.cs',
  'Theme.cs',
  'Native.cs',
  'Ui.cs',
  'Glass.cs',
  'Composition.cs',
  'MainWindow.cs',
  'UsagePage.cs',
  'IslandWindow.cs',
  'Cards.cs',
  'CardArt.cs',
  'CardStage.cs',
  'CardFace.cs',
  'Pixels.cs',
  'Bits.cs',
  'Smash.cs',
  'SmashPaint.cs',
  'Sound.cs',
  'StickerPage.cs',
] as const
/** 窗口程序的清单（按每块显示器的缩放比例画），编译时嵌进 exe，内容也算进构建号。 */
const WINDOW_MANIFEST = 'app.manifest'
/** 窗口程序的图标，由 tools/icon/build.js 画出来，同样嵌进 exe、算进构建号。 */
const WINDOW_ICON = 'app.ico'
/** 抽卡用的图和字体，嵌进 exe，程序里按文件名取；同样算进构建号。 */
const WINDOW_RESOURCES = ['stickers.png', 'cards.png', 'smash.png', 'names.ttf'] as const
/** csc.exe 在 Windows 目录下的位置：先 64 位，再 32 位。 */
const CSC_DIRS = [
  'Microsoft.NET\\Framework64\\v4.0.30319',
  'Microsoft.NET\\Framework\\v4.0.30319',
] as const
const COMPILE_TIMEOUT_MS = 90_000
const LAUNCH_TIMEOUT_MS = 15_000
const WINDOW_OPENED = '会话看板独立窗口已打开。'

export const GROUP_ORDER: readonly BoardGroup[] = ['waiting', 'failed', 'done', 'running', 'stopped']
const MARKS: readonly SessionMark[] = ['needs_input', 'failed', 'working', 'unread', 'idle']

// 存储结构变了就改 shape 标签：旧版本存下的值会被当作初始值丢弃。
const data = atom(
  { plugin: 'session-board', key: 'data' } as const,
  { rows: [], fetchedAt: 0, error: null } as BoardData,
  { shape: 'board-2' },
)
const filter = atom(
  { plugin: 'session-board', key: 'filter' } as const,
  'all' as BoardFilter,
)
const stars = atom(
  { plugin: 'session-board', key: 'stars' } as const,
  [] as string[],
  { shape: 'stars-1' },
)

type RawSession = {
  sessionId: string
  title?: unknown
  cwd?: unknown
  isRunning?: unknown
  isArchived?: unknown
  state?: unknown
  lastActivityAt?: unknown
  link?: unknown
}

export function projectOf(cwd: string): string {
  const parts = cwd.split(/[\\/]+/).filter(part => part !== '')
  if (parts.length === 0 || parts.some(part => part.toLowerCase() === 'scratch-workspaces')) {
    return '无文件夹'
  }
  const worktree = parts.findIndex(
    (part, i) => part === '.claude' && parts[i + 1] === 'worktrees',
  )
  if (worktree > 0) {
    return parts[worktree - 1] ?? '无文件夹'
  }
  return parts[parts.length - 1] ?? '无文件夹'
}

/** 链接会交给系统打开，只认应用自己的 claude:// 链接。 */
function appLink(value: unknown): string | null {
  return typeof value === 'string' && /^claude:\/\//i.test(value) ? value : null
}

function markOf(value: unknown): SessionMark | null {
  return MARKS.find(one => one === value) ?? null
}

function rowOf(item: RawSession): BoardRow | null {
  if (item.isArchived === true) return null
  const at = typeof item.lastActivityAt === 'string' ? Date.parse(item.lastActivityAt) : Number.NaN
  return {
    id: item.sessionId,
    title: typeof item.title === 'string' && item.title !== '' ? item.title : '（未命名会话）',
    project: projectOf(typeof item.cwd === 'string' ? item.cwd : ''),
    isRunning: item.isRunning === true,
    mark: markOf(item.state),
    lastActivityAt: Number.isFinite(at) ? at : 0,
    link: appLink(item.link),
  }
}

function isFiniteNumber(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value)
}

/** 快照文件里的一行，可能是别的会话（或旧版本插件）写的：逐项核对，对不上就跳过。 */
function snapshotRowOf(item: unknown): (BoardRow & { starred: boolean }) | null {
  if (item === null || typeof item !== 'object') return null
  const { id, title, project, isRunning, mark, lastActivityAt, link, starred } = item as Record<string, unknown>
  if (typeof id !== 'string' || typeof title !== 'string' || typeof project !== 'string' ||
      typeof isRunning !== 'boolean' || !isFiniteNumber(lastActivityAt)) return null
  return { id, title, project, isRunning, mark: markOf(mark), lastActivityAt, link: appLink(link), starred: starred === true }
}

/** 解析一份快照文件；版本或时间对不上时返回 null。 */
export function snapshotOf(value: unknown): WriterSnapshot | null {
  if (value === null || typeof value !== 'object') return null
  const { version, requestedAt, writtenAt, checkedAt, error, rows, listLimit } = value as Record<string, unknown>
  if (version !== 2 || !isFiniteNumber(requestedAt) || !isFiniteNumber(writtenAt) || !Array.isArray(rows)) return null
  return {
    version: 2,
    requestedAt,
    writtenAt,
    checkedAt: isFiniteNumber(checkedAt) ? checkedAt : writtenAt,
    error: typeof error === 'string' ? error : null,
    rows: rows.map(snapshotRowOf).filter((row): row is BoardRow & { starred: boolean } => row !== null),
    ...(Number.isInteger(listLimit) && (listLimit as number) > 0 ? { listLimit: listLimit as number } : {}),
  }
}

/** 会话工具返回的是 JSON（数组或对象）。不是时，多半是引擎把太长的结果换成了一句说明。 */
function isJsonText(text: string): boolean {
  return /^\s*[[{]/.test(text)
}

/** 解析 list_sessions 的结果（数组）或 get_session 的结果（单个对象）。 */
export function parseSessions(text: string): BoardRow[] {
  if (!isJsonText(text)) {
    // 原样报出那句话的第一行，比 JSON 解析错误好懂。
    const first = text.trim().split('\n')[0] ?? ''
    throw new Error(first === '' ? '会话工具没有返回内容' : first.slice(0, 160))
  }
  const raw: unknown = JSON.parse(text)
  const items: unknown[] = Array.isArray(raw) ? raw : [raw]
  const sessions = items.filter(
    (item): item is RawSession => typeof (item as Partial<RawSession> | null)?.sessionId === 'string',
  )
  // 有内容却一条会话都认不出：是错误对象或格式变了，不是“没有会话”，不能拿它清空列表。
  if (items.length > 0 && sessions.length === 0) {
    throw new Error(`会话工具返回的不是会话：${text.trim().slice(0, 120)}`)
  }
  return sessions.map(rowOf).filter((row): row is BoardRow => row !== null)
}

/** 按侧边栏标记分组；应用没给标记时只分运行中和已停下。 */
export function groupOf(row: BoardRow): BoardGroup {
  switch (row.mark) {
    case 'needs_input':
      return 'waiting'
    case 'failed':
      return 'failed'
    case 'working':
      return 'running'
    case 'unread':
      return 'done'
    case 'idle':
      return 'stopped'
    default:
      return row.isRunning ? 'running' : 'stopped'
  }
}

export function headingOf(group: BoardGroup, mode: BoardFilter): string {
  switch (group) {
    case 'waiting':
      return '等你处理'
    case 'failed':
      return '出错'
    case 'running':
      return '运行中'
    case 'done':
      return '完成未读'
    case 'stopped':
      return mode === 'all' ? '已停下 · 24 小时内' : '已停下'
  }
}

export function ago(ms: number): string {
  const minutes = Math.floor(Math.max(0, ms) / 60_000)
  if (minutes < 1) return '刚刚'
  if (minutes < 60) return `${minutes} 分钟前`
  const hours = Math.floor(minutes / 60)
  if (hours < 24) return `${hours} 小时前`
  return `${Math.floor(hours / 24)} 天前`
}

function textOf(result: McpToolResult): string {
  return result.content
    .map(block => {
      const { type, text } = block as { type?: unknown; text?: unknown }
      return type === 'text' && typeof text === 'string' ? text : ''
    })
    .join('')
}

function messageOf(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

/**
 * 会话第一次被看到在运行时的最后活动时间。运行中的会话一直有新动静，按最后活动时间排会隔几秒互换位置，
 * 所以按开始运行的先后排；独立窗口也是这样排的。
 */
const runningSince = new Map<string, number>()

function byRecent(a: BoardRow, b: BoardRow): number {
  const at = (row: BoardRow) => runningSince.get(row.id) ?? row.lastActivityAt
  return at(b) - at(a)
}

function idsOf(value: unknown): string[] {
  return Array.isArray(value) ? value.filter((id): id is string => typeof id === 'string') : []
}

/** 一个目录里各个 .json 上次读到的内容；修改时间和大小没变就不重读。 */
type FolderCache<T> = Map<string, { stamp: string; value: T }>

/** 读一个目录里所有的 .json，返回文件名和内容。目录还没有时是空的。 */
async function readFolder<T>(
  $: EngineInterface,
  folder: string,
  cache: FolderCache<T>,
  parse: (file: string, name: string, last: T | undefined) => Promise<T>,
): Promise<Array<[string, T]>> {
  const entries = await $.fs.list(folder).catch((error: unknown) => {
    if (/\bENOENT\b/.test(messageOf(error))) return []
    throw error
  })
  const found = new Map<string, T>()
  for (const { kind, name, mtimeMs, size } of entries) {
    if (kind !== 'file' || !name.endsWith('.json')) continue
    const stamp = `${mtimeMs}:${size}`
    let known = cache.get(name)
    if (known?.stamp !== stamp) {
      known = { stamp, value: await parse(`${folder}/${name}`, name, known?.value) }
      cache.set(name, known)
    }
    found.set(name, known.value)
  }
  for (const name of [...cache.keys()]) {
    if (!found.has(name)) cache.delete(name)
  }
  return [...found]
}

type Star = { id: string; starred: boolean }
const starCache: FolderCache<Star> = new Map()
/** 旧 stars.json 里的关注。现在没有谁再写这个文件，每次加载只读一次。 */
let legacyStars: string[] | undefined

/**
 * 旧 stars.json 提供基线，stars/<ID>.json 的 desired 状态始终优先。
 * 任一文件暂时读不了时保留本会话上次成功结果，不写回聚合数组。
 */
async function loadStars($: EngineInterface): Promise<string[]> {
  try {
    const { dir } = await pluginData($)
    const file = `${dir}/${STARS_NAME}.json`
    legacyStars ??= (await $.fs.exists(file)) ? idsOf(JSON.parse(await $.fs.read(file))) : []
    const current = new Set(legacyStars)
    const each = await readFolder($, `${dir}/${STARS_NAME}`, starCache, async (path, name) => {
      const { version, id, starred } = (JSON.parse(await $.fs.read(path)) ?? {}) as Record<string, unknown>
      if (version !== 1 || typeof id !== 'string' || typeof starred !== 'boolean' || name !== `${identityKey(id)}.json`) {
        throw new Error('关注文件格式不对')
      }
      return { id, starred }
    })
    for (const [, { id, starred }] of each) {
      if (starred) current.add(id)
      else current.delete(id)
    }
    return [...current]
  } catch {
    return [...(await read($, stars))]
  }
}

let starQueue: Promise<void> = Promise.resolve()

function toggleStar($: EngineInterface, id: string): Promise<void> {
  const next = starQueue.then(() => toggleStarOnce($, id))
  starQueue = next.catch(() => undefined)
  return next
}

async function toggleStarOnce($: EngineInterface, id: string): Promise<void> {
  const current = await loadStars($)
  const next = current.includes(id) ? current.filter(one => one !== id) : [...current, id]
  try {
    await writeJson($, `${STARS_NAME}/${identityKey(id)}`, { version: 1, id, starred: next.includes(id) })
  } catch (error) {
    $.ui.toast(`关注没有保存：${messageOf(error)}`)
    return
  }
  await update($, stars, () => next)
}

async function openSession($: EngineInterface, row: BoardRow): Promise<void> {
  if (row.link === null) {
    $.ui.toast('这个会话没有跳转链接（组织可能关闭了应用链接），请在侧边栏打开')
    return
  }
  // 依次试各平台打开链接的程序：启动不了（该平台没有这个程序）才换下一个。
  // explorer.exe 打开链接成功时也常返回非 0 退出码，所以不看退出码。
  let lastError: unknown
  for (const opener of OPENERS) {
    try {
      await $.process.run([opener, row.link], { timeoutMs: 10_000 })
      return
    } catch (error) {
      lastError = error
    }
  }
  $.ui.toast(`打开会话失败：${messageOf(lastError)}`)
}

async function isOnDesktop($: EngineInterface): Promise<boolean> {
  try {
    return (await $.session.surfaces()).includes('desktop')
  } catch {
    return false
  }
}

/** 和窗口共用的数据目录，和给本会话临时文件起名用的标记。 */
type DataPaths = { dir: string; token: string; writer: string }

/**
 * 没装 Claude 的人单独安装过的窗口，数据在用户目录下的 .session-board 里。后来又装了插件时，插件也用它，
 * 不然会开出两个窗口，各攒各的卡。窗口那边的规则在 App.cs 的 Options.Parse。
 */
async function standaloneData($: EngineInterface): Promise<string | undefined> {
  const home = await $.env.get('USERPROFILE').catch(() => undefined)
  if (home === undefined || home === '') return undefined
  const dir = `${home}/.session-board`
  return (await $.fs.exists(dir).catch(() => false)) ? dir : undefined
}

let dataPaths: Promise<DataPaths> | undefined

function pluginData($: EngineInterface): Promise<DataPaths> {
  dataPaths ??= Promise.all([$.process.hookEnv(), standaloneData($)]).then(([env, standalone]) => {
    const dir = standalone ?? env.CLAUDE_PLUGIN_DATA
    if (dir === undefined || dir === '') {
      throw new Error('拿不到插件数据目录')
    }
    const token = (env.CLAUDE_CODE_SESSION_ID ?? 'session').replace(/[^\w-]/g, '')
    return { dir, token, writer: identityKey(env.CLAUDE_CODE_SESSION_ID ?? 'session') }
  })
  dataPaths.catch(() => {
    dataPaths = undefined
  })
  return dataPaths
}

/**
 * Windows 上，别的进程（独立窗口、别的会话、杀毒软件）正开着目标文件时，
 * 用改名覆盖它会被拒绝，哪怕对方允许删除也一样。对方读完就放开，所以这类错误稍等再试。
 */
const BUSY_FILE = /\b(EPERM|EACCES|EBUSY)\b/
/** 每次重试前等多久，合计约 0.8 秒。 */
const REPLACE_RETRY_MS = [20, 40, 80, 160, 500]

/** 用改名把 from 整体换成 to；目标文件一时被占用就重试，最后还是失败时删掉 from。 */
async function replaceFile($: EngineInterface, from: string, to: string): Promise<void> {
  for (let attempt = 0; ; attempt++) {
    try {
      await $.fs.rename(from, to)
      return
    } catch (error) {
      const wait = REPLACE_RETRY_MS[attempt]
      if (wait === undefined || !BUSY_FILE.test(messageOf(error))) {
        await $.fs.remove(from).catch(() => undefined)
        throw error
      }
      await $.clock.sleep(wait)
    }
  }
}

/**
 * 写几个会话都会写的 <name>.json：先写本会话的临时文件再改名，几个会话同时写也不会互相截断。
 * 改名要花写入七八倍的处理器时间，所以只有本会话写、又写得勤的快照和 peers 文件直接覆盖写，
 * 读的一方碰上写了一半的，就先用上次读到的。
 */
let writeSequence = 0

async function writeJson($: EngineInterface, name: string, value: unknown): Promise<void> {
  const { dir, writer } = await pluginData($)
  const tmp = `${dir}/${name}.${writer}.${++writeSequence}.tmp`
  await $.fs.write(tmp, JSON.stringify(value))
  await replaceFile($, tmp, `${dir}/${name}.json`)
}

let hasWarnedSnapshot = false
let ownSnapshot: WriterSnapshot = { version: 2, requestedAt: 0, writtenAt: 0, checkedAt: 0, error: null, rows: [] }
let loadedOwnSnapshot = false
let prunedAt = 0

/**
 * 每个会话只写自己的 snapshots/<writer>.json，不碰其他写者的结果；refresh 排着队，不会同时写两次。
 * 写成后每隔 PRUNE_MS 顺手删掉用不上的旧快照、peers 文件和旧版没写完的临时文件：
 * 这时自己刚写好一份成功列表，窗口不会因此没有数据可用。
 */
async function writeSnapshot(
  $: EngineInterface,
  rows: readonly BoardRow[],
  starred: readonly string[],
  requestedAt: number,
  writtenAt: number,
): Promise<void> {
  try {
    const { dir, writer } = await pluginData($)
    ownSnapshot = {
      version: 2,
      requestedAt,
      writtenAt,
      checkedAt: writtenAt,
      error: null,
      rows: rows.map(row => ({ ...row, starred: starred.includes(row.id) })),
      listLimit,
    }
    loadedOwnSnapshot = true
    await $.fs.write(`${dir}/${SNAPSHOTS_DIR}/${writer}.json`, JSON.stringify(ownSnapshot))
    if (writtenAt - prunedAt < PRUNE_MS) return
    prunedAt = writtenAt
    for (const [folder, keep] of Object.entries(KEEP_MS)) {
      for (const entry of await $.fs.list(`${dir}/${folder}`).catch(() => [])) {
        if (entry.kind !== 'file' || writtenAt - entry.mtimeMs <= keep) continue
        // 几个会话可能同时在清，别人已经删掉的不用管。
        await $.fs.remove(`${dir}/${folder}/${entry.name}`).catch(() => undefined)
      }
    }
  } catch (error) {
    if (!hasWarnedSnapshot) {
      hasWarnedSnapshot = true
      $.ui.toast(`会话看板写不了给独立窗口的数据：${messageOf(error)}`)
    }
  }
}

/**
 * 读取失败时保留本写者上次成功的 rows、requestedAt 和 writtenAt，只更新 checkedAt/error。
 * 窗口统一选择最新成功列表，再合并失败诊断；本函数不读改写其他写者的快照。
 */
async function noteFailure($: EngineInterface, error: string): Promise<void> {
  try {
    const { dir, writer } = await pluginData($)
    if (!loadedOwnSnapshot) {
      const file = `${dir}/${SNAPSHOTS_DIR}/${writer}.json`
      if (await $.fs.exists(file)) {
        const saved = snapshotOf(JSON.parse(await $.fs.read(file)))
        if (saved === null) return
        ownSnapshot = saved
      }
      loadedOwnSnapshot = true
    }
    ownSnapshot = { ...ownSnapshot, checkedAt: await $.clock.now(), error }
    await $.fs.write(`${dir}/${SNAPSHOTS_DIR}/${writer}.json`, JSON.stringify(ownSnapshot))
  } catch {
    // 下一轮再试。
  }
}

async function callTool($: EngineInterface, tool: string, args: Record<string, unknown>): Promise<string> {
  const result = await $.mcp.call(SERVER, tool, args)
  const text = textOf(result)
  if (result.isError) {
    throw new Error(text === '' ? '会话工具返回错误' : text)
  }
  return text
}

async function callSessions(
  $: EngineInterface,
  tool: string,
  args: Record<string, unknown>,
): Promise<BoardRow[]> {
  return parseSessions(await callTool($, tool, args))
}

/**
 * 这次读多少个会话：上次结果的每条平均长度能让这次的结果落在 RESULT_BUDGET 以内。
 * 有的引擎版本在结果太长时给的不是会话列表，而是一句「结果太长、已存到文件」；
 * 这时减半重读，并把减半后的条数记成上限，之后按长度算出的条数也不超过它（插件重新加载后从头试起）。
 * 本会话还没读过时，照最新快照的写者算出的条数读，免得刚启动的会话只读 40 条、看板一下少掉一截。
 */
let listLimit = FIRST_LIST_LIMIT
let listCeiling = MAX_LIST_LIMIT
let hasMeasuredLimit = false

async function listSessions($: EngineInterface): Promise<BoardRow[]> {
  const shared = hasMeasuredLimit ? undefined : (await latestSnapshot($))?.snapshot.listLimit
  if (shared !== undefined) listLimit = Math.min(listCeiling, Math.max(MIN_LIST_LIMIT, shared))
  for (;;) {
    const text = await callTool($, 'list_sessions', { limit: listLimit })
    if (!isJsonText(text) && listLimit > MIN_LIST_LIMIT) {
      listCeiling = listLimit = Math.max(MIN_LIST_LIMIT, Math.floor(listLimit / 2))
      continue
    }
    const rows = parseSessions(text)
    if (rows.length > 0) {
      const fits = Math.floor((RESULT_BUDGET * rows.length) / text.length)
      listLimit = Math.min(listCeiling, Math.max(MIN_LIST_LIMIT, fits))
      hasMeasuredLimit = true
    }
    return rows
  }
}

// ───────────────────────── 本会话的实时动态 ─────────────────────────

/** 本会话在会话管理工具里的 id；读到 get_session("self") 以后才知道。 */
let selfId: string | undefined
/** list_sessions 不含本会话，本会话那一行单独读。selfReadAt 为 0 表示还没读过；状态变了 isSelfStale 为 true。 */
let selfRow: BoardRow | undefined
let selfReadAt = 0
let isSelfStale = false

/** 本会话那一行：SELF_REFRESH_MS 内读过、状态也没变，就用上次的，免得每次轮询都多调一次工具。 */
async function readSelf($: EngineInterface, now: number): Promise<BoardRow | undefined> {
  if (selfReadAt !== 0 && !isSelfStale && now - selfReadAt < SELF_REFRESH_MS) return selfRow
  selfReadAt = now
  isSelfStale = false
  try {
    const [self] = await callSessions($, 'get_session', { session_id: 'self' })
    if (self !== undefined) {
      selfRow = self
      selfId = self.id
    }
  } catch {
    // 旧版应用不认 "self"：只是少列当前会话，过一阵再试。
  }
  return selfRow
}

/** 照上次看到的 window.alive，独立窗口到这个时刻为止都算开着，不用再看文件。 */
let windowOpenUntil = 0

/** 独立窗口开着时每 10 秒改一次 window.alive；最近改过就算开着。 */
async function isWindowOpen($: EngineInterface, now: number): Promise<boolean> {
  if (now < windowOpenUntil) return true
  const { dir } = await pluginData($)
  const alive = await $.fs.stat(`${dir}/${WINDOW_ALIVE}`).catch(() => undefined)
  windowOpenUntil = alive === undefined ? 0 : alive.mtimeMs + WINDOW_ALIVE_MS
  return now < windowOpenUntil
}

/** 本会话主循环的动态。模块变量：插件重新加载时从头开始，下一轮开始时又会填上。 */
const live: { turnId: string | null; activity: string; answer: string } = {
  turnId: null,
  activity: '',
  answer: '',
}
let publishTimer: Timer | undefined
let stopPoller: Timer | undefined
let isTakingStop = false

/** 会话 id 用作文件名时的写法；独立窗口用同样的规则找文件。 */
export function fileKey(id: string): string {
  return id.replace(/[^A-Za-z0-9_-]/g, '_')
}

/** 仅原样保留小写 ASCII、数字和短横线；其余（含下划线）编码，兼容 Windows plain-name 检查。 */
export function identityKey(id: string): string {
  return `id-${id.replace(/[^a-z0-9-]/g, char => `_${char.charCodeAt(0).toString(16).padStart(4, '0')}`)}`
}

/** 取第一行非空文字，去掉行首的 Markdown 记号和粗体、代码标记，过长时截断。 */
export function oneLine(text: string, max = ACTIVITY_MAX): string {
  const line = text.split(/\r?\n/).map(part => part.trim()).find(part => part !== '') ?? ''
  const plain = line
    .replace(/^(#+|>|[-*+]|\d+\.)\s+/, '')
    .replace(/\*\*|`/g, '')
    .replace(/\s+/g, ' ')
    .trim()
  return plain.length > max ? `${plain.slice(0, max - 1)}…` : plain
}

function field(e: object, key: string): string {
  const value = (e as Record<string, unknown>)[key]
  return typeof value === 'string' ? value : ''
}

/** AskUserQuestion 问的第一个问题。 */
function firstQuestion(e: object): string {
  const { questions } = e as { questions?: unknown }
  const first: unknown = Array.isArray(questions) ? questions[0] : undefined
  return typeof first === 'object' && first !== null ? oneLine(field(first, 'question')) : ''
}

function baseName(path: string): string {
  return path.split(/[\\/]/).filter(part => part !== '').pop() ?? ''
}

function hostOf(url: string): string {
  return /^[a-z][a-z0-9+.-]*:\/\/([^/?#]+)/i.exec(url)?.[1] ?? oneLine(url, 40)
}

/**
 * 工具调用对应的一句动态：调用前是“正在…”，成功后是“已…”。
 * 记账类的工具（待办、任务列表）不改动态，返回 null。
 */
export function describeTool(e: { readonly tool: string }, done: boolean): string | null {
  const head = (doing: string, did: string) => (done ? did : doing)
  const spaced = (doing: string, did: string, what: string) =>
    what === '' ? head(doing, did) : `${head(doing, did)} ${what}`
  const colon = (doing: string, did: string, what: string) =>
    what === '' ? head(doing, did) : `${head(doing, did)}：${what}`
  const quoted = (doing: string, did: string, what: string) => {
    const text = oneLine(what, 60)
    return text === '' ? head(doing, did) : `${head(doing, did)}“${text}”`
  }
  switch (e.tool) {
    case 'Bash':
    case 'PowerShell':
      return colon('正在运行命令', '已运行命令', oneLine(field(e, 'description'), 60))
    case 'Read':
      return spaced('正在读', '已读', baseName(field(e, 'file_path')))
    case 'Write':
      return spaced('正在写', '已写', baseName(field(e, 'file_path')))
    case 'Edit':
    case 'MultiEdit':
      return spaced('正在修改', '已修改', baseName(field(e, 'file_path')))
    case 'NotebookEdit':
      return spaced('正在修改', '已修改', baseName(field(e, 'notebook_path')))
    case 'Grep':
      return quoted('正在搜索代码', '已搜索代码', field(e, 'pattern'))
    case 'Glob':
      return spaced('正在找文件', '已找文件', oneLine(field(e, 'pattern'), 60))
    case 'WebSearch':
      return quoted('正在搜索', '已搜索', field(e, 'query'))
    case 'WebFetch':
      return spaced('正在读网页', '已读网页', hostOf(field(e, 'url')))
    case 'Agent':
    case 'Task':
      return colon('正在交给子代理', '子代理已完成', oneLine(field(e, 'description'), 60))
    case 'Skill':
      return spaced('正在使用技能', '已使用技能', field(e, 'skill'))
    // 停下来等人的两种：直接写它在问什么、等什么。
    case 'AskUserQuestion':
      return head(firstQuestion(e) || '有问题要问你', '你已经回答了')
    case 'ExitPlanMode':
      return head('计划写好了，等你确认', '计划已确认')
    case 'TodoWrite':
    case 'ToolSearch':
      return null
  }
  if (e.tool.startsWith('mcp__')) {
    if (e.tool.startsWith('mcp__ccd_turn__')) return null
    return spaced('正在调用', '已调用', e.tool.split('__').slice(2).join('__'))
  }
  return spaced('正在使用', '已使用', e.tool)
}

/** 上次写成 peers 文件的时间，给心跳用。 */
let peerWrittenAt = 0
let publishQueue: Promise<void> = Promise.resolve()

/** 写一次 peers 文件。排着队写：同一个文件同时写两次，内容会混在一起。 */
function publishLive($: EngineInterface): Promise<void> {
  const next = publishQueue.then(() => publishLiveOnce($))
  publishQueue = next.catch(() => undefined)
  return next
}

/**
 * peers 文件只有独立窗口读：窗口没开就不写。
 * 窗口从这个文件里看到有一轮在跑，才能让它停下，所以写过以后才开始看有没有停止请求，窗口关了就不看。
 */
async function publishLiveOnce($: EngineInterface): Promise<void> {
  if (selfId === undefined) return
  const at = await $.clock.now()
  if (!(await isWindowOpen($, at))) {
    ignoreStops()
    return
  }
  const peer: PeerSnapshot = {
    version: 2,
    id: selfId,
    at,
    running: live.turnId !== null,
    turnId: live.turnId,
    activity: live.activity,
    answer: live.answer,
  }
  try {
    const { dir } = await pluginData($)
    await $.fs.write(`${dir}/${PEERS_DIR}/${fileKey(selfId)}.json`, JSON.stringify(peer))
    peerWrittenAt = at
  } catch {
    // 写不成就等下一次变化，或者下一次看的时候。
  }
  if (live.turnId !== null) stopPoller ??= $.clock.every(STOP_POLL_MS, () => void takeStopRequest($))
}

function ignoreStops(): void {
  stopPoller?.cancel()
  stopPoller = undefined
}

function publishSoon($: EngineInterface): void {
  if (publishTimer !== undefined) return
  publishTimer = $.clock.after(PUBLISH_MS, () => {
    publishTimer = undefined
    void publishLive($)
  })
}

function setActivity($: EngineInterface, text: string): void {
  if (live.activity === text) return
  live.activity = text
  publishSoon($)
}

/** 有停止请求、请求是新的、这一轮还在跑，就停下这一轮。 */
async function takeStopRequest($: EngineInterface): Promise<void> {
  const turnId = live.turnId
  if (selfId === undefined || turnId === null || isTakingStop) return
  isTakingStop = true
  try {
    const { dir } = await pluginData($)
    const file = `${dir}/${REQUESTS_DIR}/${identityKey(selfId)}/${identityKey(turnId)}.stop`
    if (!(await $.fs.exists(file).catch(() => false))) return
    let request: unknown
    try {
      request = JSON.parse(await $.fs.read(file))
    } catch {
      // 读不懂的请求当作过期，照样删掉。
    }
    await $.fs.remove(file).catch(error => $.ui.toast(`停止请求清理失败：${messageOf(error)}`))
    if (request === null || typeof request !== 'object') return
    const { version, at, turnId: requestedTurn } = request as Record<string, unknown>
    if (version !== 2 || requestedTurn !== turnId || typeof at !== 'number' || !Number.isFinite(at)) return
    const age = (await $.clock.now()) - at
    if (age < 0 || age > STOP_FRESH_MS) return
    if (live.turnId === turnId) await $.turn.abort({ turnId }).catch(() => undefined)
  } finally {
    isTakingStop = false
  }
}

/** 关注的会话换了分组时要弹的提示；不用提示时返回 null。 */
export function changeOf(before: BoardGroup | undefined, row: BoardRow): string | null {
  const after = groupOf(row)
  if (before === undefined || before === after) return null
  if (after === 'waiting') return '在等你处理'
  if (after === 'failed') return '出错了'
  if (after === 'done') return '已完成'
  if (before === 'running' && after === 'stopped') return row.mark === null ? '已停下' : '已完成'
  return null
}

/** 看板用上的列表（自己读的或别的会话读的）是哪次请求开始时读的；更早的列表不再用。 */
let appliedRequestedAt = 0
/** 本会话上次去读会话列表的时间，成功失败都算；没到间隔不重读。 */
let polledAt = 0

/** 把一份会话列表用到看板上；关注的会话换了分组就提示。返回当前的关注列表。 */
async function applyRows(
  $: EngineInterface,
  rows: BoardRow[],
  requestedAt: number,
  fetchedAt: number,
): Promise<string[]> {
  const before = await read($, data)
  const groupBefore = new Map(before.rows.map(row => [row.id, groupOf(row)] as const))
  const starred = await loadStars($)
  appliedRequestedAt = requestedAt
  for (const row of rows) {
    if (groupOf(row) !== 'running') runningSince.delete(row.id)
    else if (!runningSince.has(row.id)) runningSince.set(row.id, row.lastActivityAt)
  }
  await update($, stars, () => starred)
  await update($, data, () => ({ rows, fetchedAt, error: null }))
  if (before.fetchedAt !== 0) {
    for (const row of rows) {
      if (row.id === selfId || !starred.includes(row.id)) continue
      const change = changeOf(groupBefore.get(row.id), row)
      if (change !== null) {
        $.ui.toast(`关注的会话「${row.title}」${change}`)
      }
    }
  }
  return starred
}

/** 读一次会话列表并更新看板和快照；成功返回 true。 */
let refreshQueue: Promise<boolean> = Promise.resolve(true)

function refresh($: EngineInterface): Promise<boolean> {
  const next = refreshQueue.then(() => refreshOnce($))
  refreshQueue = next.catch(() => false)
  return next
}

async function refreshOnce($: EngineInterface): Promise<boolean> {
  const now = await $.clock.now()
  polledAt = now
  let rows: BoardRow[]
  try {
    rows = await listSessions($)
  } catch (error) {
    const message = messageOf(error)
    await update($, data, board => ({ ...board, error: message }))
    if (ownSnapshot.writtenAt > 0 || (await isOnDesktop($))) await noteFailure($, message)
    return false
  }
  const self = await readSelf($, now)
  if (self !== undefined) rows = [self, ...rows.filter(row => row.id !== self.id)]
  const completedAt = await $.clock.now()
  const starred = await applyRows($, rows, now, completedAt)
  await writeSnapshot($, rows, starred, now, completedAt)
  return true
}

/** get_usage 结果里的各档额度；按量付费、没有额度时是空列表，这次没拿到时是 null。 */
export function parseQuota(text: string): QuotaWindow[] | null {
  const { plan } = JSON.parse(text) as { plan?: { status?: unknown; windows?: unknown } }
  if (plan?.status === 'not_applicable') return []
  if (plan?.status !== 'ok' || !Array.isArray(plan.windows)) return null
  return plan.windows.flatMap(({ label, percentUsed, resetsAt }: Record<string, unknown>) =>
    typeof label === 'string' && typeof percentUsed === 'number'
      ? [{ label, percentUsed, resetsAt: typeof resetsAt === 'string' ? resetsAt : null }]
      : [],
  )
}

/** 本会话上次去读额度的时间，成功失败都算。 */
let quotaAskedAt = 0

/**
 * 读 Claude 订阅的剩余额度，写进 quota.json。只在刚自己读过会话列表时调用，平时只有一个会话在读；
 * 换成另一个会话读时，看文件的修改时间，不会提前重读。没拿到就留着上次的。
 */
async function refreshQuota($: EngineInterface, now: number): Promise<void> {
  if (now - quotaAskedAt < QUOTA_FRESH_MS || !(await isWindowOpen($, now))) return
  const { dir } = await pluginData($)
  const saved = await $.fs.stat(`${dir}/${QUOTA_NAME}.json`).catch(() => undefined)
  if (saved !== undefined && now - saved.mtimeMs < QUOTA_FRESH_MS) return
  quotaAskedAt = now
  // 旧版应用没有这个工具。
  const text = await callTool($, 'get_usage', {}).catch(() => undefined)
  const windows = text === undefined ? null : parseQuota(text)
  if (windows !== null) await writeJson($, QUOTA_NAME, { version: 1, at: now, windows } satisfies QuotaFile)
}

type LatestSnapshot = { name: string; snapshot: WriterSnapshot }

/** null 表示读不懂。 */
const snapshotCache: FolderCache<WriterSnapshot | null> = new Map()

/**
 * 所有会话写的快照里最新的一份成功列表：按 requestedAt 取最大的，同值取文件名小的，和独立窗口的选法一样。
 * 只重读变了的文件，通常一次只有刚读过列表的那个会话的文件变了。
 */
async function latestSnapshot($: EngineInterface): Promise<LatestSnapshot | undefined> {
  const { dir, writer } = await pluginData($)
  const all = await readFolder($, `${dir}/${SNAPSHOTS_DIR}`, snapshotCache, async (path, name, last = null) => {
    // 自己写的就在内存里。
    if (loadedOwnSnapshot && name === `${writer}.json`) return ownSnapshot
    // 碰上写了一半的，先用上次读到的；它写完文件又变了，下次会重读。
    return $.fs
      .read(path)
      .then(text => snapshotOf(JSON.parse(text)))
      .catch(() => last)
  }).catch(() => [])
  let latest: LatestSnapshot | undefined
  for (const [name, snapshot] of all) {
    if (snapshot === null) continue
    if (
      latest === undefined ||
      snapshot.requestedAt > latest.snapshot.requestedAt ||
      (snapshot.requestedAt === latest.snapshot.requestedAt && name < latest.name)
    ) {
      latest = { name, snapshot }
    }
  }
  return latest
}

/** 别的会话读到了更新的列表：直接用它，本会话不用再调会话工具。 */
async function adopt($: EngineInterface, latest: LatestSnapshot | undefined): Promise<void> {
  if (latest === undefined || latest.snapshot.requestedAt <= appliedRequestedAt) return
  const rows = latest.snapshot.rows.map(({ starred: _, ...row }) => row)
  await applyRows($, rows, latest.snapshot.requestedAt, latest.snapshot.writtenAt)
}

/** 本会话的看板面板正摆在界面上。 */
async function isPaneShown($: EngineInterface): Promise<boolean> {
  const panes = await $.ui.panes().catch(() => [])
  return panes.some(pane => pane.id === PANE && pane.isPlaced)
}

/**
 * 有人在看时，这份列表最多可以多旧。平时是 FRESH_MS；有会话在运行，又有变化只能从列表里看出来时是 BUSY_FRESH_MS：
 * 在运行的会话里有没跑着本插件的（插件没加载的、别处的），它完成或要你处理时自己不会刷新；
 * 或者有刚做完的，你多半马上去看，看过以后它就变成已停下，也没有谁会来通知。做完很久没看的不算，不然会一直这样读下去。
 * 别的会话跑没跑着本插件，看它的 peers 文件是不是刚写过；独立窗口没开时都不写，就都算没有。
 */
async function freshnessOf($: EngineInterface, rows: BoardRow[], now: number): Promise<number> {
  const running = rows.filter(row => groupOf(row) === 'running')
  if (running.length === 0) return FRESH_MS
  if (rows.some(row => groupOf(row) === 'done' && now - row.lastActivityAt < JUST_DONE_MS)) return BUSY_FRESH_MS
  const others = running.filter(row => row.id !== selfId)
  if (others.length === 0) return FRESH_MS
  const { dir } = await pluginData($)
  const peers = await $.fs.list(`${dir}/${PEERS_DIR}`).catch(() => [])
  const alive = new Set(peers.filter(entry => now - entry.mtimeMs < PEER_ALIVE_MS).map(entry => entry.name))
  return others.every(row => alive.has(`${fileKey(row.id)}.json`)) ? FRESH_MS : BUSY_FRESH_MS
}

/** rows 是要列出的会话，total 是这一组实际有多少个。 */
export type ShownGroup = { group: BoardGroup; rows: BoardRow[]; total: number }

/**
 * 按当前筛选分组，只留有会话的组，按 GROUP_ORDER 排。
 * 「全部」里已停下只列 24 小时内的；「只看关注」不限时间。
 */
export function selectGroups(
  rows: readonly BoardRow[],
  mode: BoardFilter,
  starred: ReadonlySet<string>,
  now: number,
): ShownGroup[] {
  const shown = rows.filter(row =>
    mode === 'all'
      ? groupOf(row) !== 'stopped' || now - row.lastActivityAt < RECENT_MS
      : starred.has(row.id),
  )
  return GROUP_ORDER.map(group => {
    const rows = shown.filter(row => groupOf(row) === group).sort(byRecent)
    return { group, rows: rows.slice(0, MAX_PER_GROUP), total: rows.length }
  }).filter(one => one.total > 0)
}

/**
 * 小组件的行数有限，画出来的总行数不超过 bodyRows。全放得下就全列；
 * 放不下时留一行显示还有几个没列出，再按组的顺序取放得下“标题 + 一个会话”的前几组，
 * 剩下的行在这几组里轮流分，所以排在前面的组（等你处理、出错）先拿到。
 */
export function fitWidget(
  all: readonly ShownGroup[],
  bodyRows: number,
): { groups: ShownGroup[]; hidden: number } {
  const total = all.reduce((sum, one) => sum + one.total, 0)
  const fits = all.length + total <= bodyRows && all.every(one => one.rows.length === one.total)
  const room = fits ? bodyRows : Math.max(0, bodyRows - 1)
  const groups = all.slice(0, Math.floor(room / 2))
  const counts = groups.map(() => 0)
  let left = room - groups.length
  let progressed = true
  while (left > 0 && progressed) {
    progressed = false
    groups.forEach((one, i) => {
      if (left > 0 && (counts[i] ?? 0) < one.rows.length) {
        counts[i] = (counts[i] ?? 0) + 1
        left -= 1
        progressed = true
      }
    })
  }
  const shown = counts.reduce((sum, n) => sum + n, 0)
  return {
    groups: groups.map((one, i) => ({ ...one, rows: one.rows.slice(0, counts[i] ?? 0) })),
    hidden: total - shown,
  }
}

/**
 * csc 的参数。fw 是 csc.exe 所在的 .NET Framework 目录，WPF 的程序集在它下面；
 * winmd 是系统的 Windows 运行时元数据目录，浮窗的模糊层用其中的 Windows.UI.Composition。
 */
function cscArgs(
  fw: string,
  winmd: string,
  out: string,
  manifest: string,
  icon: string,
  resources: readonly string[],
  sources: readonly string[],
): string[] {
  return [
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/utf8output',
    '/codepage:65001',
    `/out:${out}`,
    `/win32manifest:${manifest}`,
    `/win32icon:${icon}`,
    ...resources.map(path => `/resource:${path},${path.slice(path.lastIndexOf('\\') + 1)}`),
    `/r:${fw}\\WPF\\PresentationFramework.dll`,
    `/r:${fw}\\WPF\\PresentationCore.dll`,
    `/r:${fw}\\WPF\\WindowsBase.dll`,
    `/r:${fw}\\System.Xaml.dll`,
    `/r:${fw}\\System.Runtime.dll`,
    `/r:${fw}\\System.Runtime.WindowsRuntime.dll`,
    `/r:${fw}\\System.Numerics.Vectors.dll`,
    `/r:${winmd}\\Windows.Foundation.winmd`,
    `/r:${winmd}\\Windows.UI.winmd`,
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Xml.dll',
    '/r:System.Numerics.dll',
    ...sources,
  ]
}

/** 参数模板也算进构建号：改了编译参数就会重新编译。 */
const BUILD_SALT = cscArgs('<fw>', '<winmd>', '<out>', '<manifest>', '<icon>', WINDOW_RESOURCES, []).join(' ')

/** FNV-1a 32 位哈希，按 UTF-8 字节算，返回 8 位十六进制。 */
function fnv1a(text: string): string {
  let hash = 0x811c9dc5
  const add = (byte: number) => {
    hash = Math.imul(hash ^ byte, 0x01000193)
  }
  for (const char of text) {
    const code = char.codePointAt(0) ?? 0
    if (code < 0x80) {
      add(code)
    } else if (code < 0x800) {
      add(0xc0 | (code >> 6))
      add(0x80 | (code & 0x3f))
    } else if (code < 0x10000) {
      add(0xe0 | (code >> 12))
      add(0x80 | ((code >> 6) & 0x3f))
      add(0x80 | (code & 0x3f))
    } else {
      add(0xf0 | (code >> 18))
      add(0x80 | ((code >> 12) & 0x3f))
      add(0x80 | ((code >> 6) & 0x3f))
      add(0x80 | (code & 0x3f))
    }
  }
  return (hash >>> 0).toString(16).padStart(8, '0')
}

/** 交给 Windows 程序的路径统一用反斜杠。 */
function winPath(path: string): string {
  return path.replace(/\//g, '\\')
}

/** 找 .NET Framework 4 自带的 csc.exe：先在 WINDIR（或 SystemRoot）下找，再在 C:\Windows 下找。 */
async function findCsc($: EngineInterface): Promise<{ csc: string; windows: string }> {
  const windir =
    (await $.env.get('WINDIR').catch(() => undefined)) ||
    (await $.env.get('SystemRoot').catch(() => undefined))
  const roots = [windir, 'C:\\Windows']
    .filter((root): root is string => root !== undefined && root !== '')
    .map(root => winPath(root).replace(/\\+$/, ''))
  const seen = new Set<string>()
  for (const root of roots) {
    for (const dir of CSC_DIRS) {
      const csc = `${root}\\${dir}\\csc.exe`
      if (seen.has(csc.toLowerCase())) continue
      seen.add(csc.toLowerCase())
      if (await $.fs.exists(csc).catch(() => false)) return { csc, windows: root }
    }
  }
  throw new Error('找不到 Windows 自带的 .NET Framework 4 编译器（csc.exe）')
}

/** csc 失败时取一行原因：先找含 error CS 的那行，再退到输出的第一行，最后是退出码。 */
function compileError({ exitCode, stdout, stderr }: ProcessRunResult): string {
  const lines = `${stdout}\n${stderr}`
    .split(/\r?\n/)
    .map(line => line.trim())
    .filter(line => line !== '')
  return lines.find(line => line.includes('error CS')) ?? lines[0] ?? `退出码 ${exitCode}`
}

/** 用 folder 里的源文件编译出 exe；exe 已经在了就什么都不做。先编译到本会话的临时文件，成功后再改名。 */
async function compileWindow(
  $: EngineInterface,
  { dir, token }: DataPaths,
  exe: string,
  folder: string,
): Promise<void> {
  if (await $.fs.exists(exe)) return
  const { csc, windows } = await findCsc($)
  const fw = csc.slice(0, csc.lastIndexOf('\\'))
  const winmd = `${windows}\\System32\\WinMetadata`
  const tmp = `${exe}.${token}.tmp.exe`
  // csc 不会自己建输出目录，$.fs.write 会：先写个占位文件把目录建出来。
  await $.fs.write(`${dir}/window/.keep`, '')
  $.ui.toast('正在编译会话看板独立窗口，第一次打开要等几秒…')
  const source = (name: string) => winPath(`${folder}/${name}`)
  const args = cscArgs(
    fw,
    winmd,
    winPath(tmp),
    source(WINDOW_MANIFEST),
    source(WINDOW_ICON),
    WINDOW_RESOURCES.map(source),
    WINDOW_SOURCES.map(source),
  )
  const result = await $.process.run([csc, ...args], {
    timeoutMs: COMPILE_TIMEOUT_MS,
  })
  if (result.exitCode !== 0) {
    throw new Error(`编译窗口程序出错：${compileError(result)}`)
  }
  try {
    await $.fs.rename(tmp, exe)
  } catch (error) {
    // 另一个会话同时编译出了同一个 exe，并且已经在运行（文件被占用）：用它的就行。
    if (!(await $.fs.exists(exe))) throw error
    await $.fs.remove(tmp).catch(() => undefined)
  }
}

/** 正在进行的编译，按构建号记：同时点两次只编译一次。 */
const builds = new Map<string, Promise<void>>()

/** 确保当前源码对应的窗口程序已编译好，返回 exe 的路径。 */
async function buildWindow($: EngineInterface, paths: DataPaths): Promise<string> {
  const folder = `${$.plugin.root}/window`
  const texts = [...WINDOW_SOURCES, WINDOW_MANIFEST]
  const files = [...texts, WINDOW_ICON, ...WINDOW_RESOURCES]
  const contents = await Promise.all(
    files.map((name, i) => {
      const path = `${folder}/${name}`
      // 图标、图和字体是二进制，取它的 base64。
      const content = i < texts.length ? $.fs.read(path) : $.fs.read(path, { as: 'bytes' }).then(({ base64 }) => base64)
      return content.catch((error: unknown) => {
        throw new Error(`读不到窗口源文件 ${name}：${messageOf(error)}`)
      })
    }),
  )
  const id = fnv1a([BUILD_SALT, ...files.flatMap((name, i) => [name, contents[i] ?? ''])].join('\0'))
  const exe = `${paths.dir}/window/SessionBoard-${id}.exe`
  let build = builds.get(id)
  if (build === undefined) {
    build = compileWindow($, paths, exe, folder).finally(() => builds.delete(id))
    builds.set(id, build)
  }
  await build
  return exe
}

/**
 * 启动独立窗口：exe 会再起一个脱离的自己然后马上退出，所以退出码 0 就算打开了。
 * 窗口自己保证只开一个，已开着时把它提到前面。
 */
async function launchWindow($: EngineInterface): Promise<void> {
  const paths = await pluginData($)
  const exe = await buildWindow($, paths)
  const result = await $.process.run([winPath(exe), '--launch', '--data', winPath(paths.dir)], {
    timeoutMs: LAUNCH_TIMEOUT_MS,
  })
  if (result.exitCode !== 0) {
    throw new Error(result.stderr.trim() || `退出码 ${result.exitCode}`)
  }
  await removeOldBuilds($, paths.dir, exe)
}

/**
 * 删掉旧源码编译出的 exe。新窗口启动时会让旧版本退出；
 * 旧版本还没退出时文件被占用，删不掉就留到下次。
 */
async function removeOldBuilds($: EngineInterface, dir: string, current: string): Promise<void> {
  const keep = current.slice(current.lastIndexOf('/') + 1)
  const entries = await $.fs.list(`${dir}/window`).catch(() => [])
  for (const entry of entries) {
    if (entry.kind !== 'file' || entry.name === keep || !/^SessionBoard-[0-9a-f]{8}\.exe$/.test(entry.name)) continue
    await $.fs.remove(`${dir}/window/${entry.name}`).catch(() => undefined)
  }
}

/** 本会话状态变了、或刚打开独立窗口时提前刷新一次；在 session.start 里接上。 */
let kick: (() => void) | undefined

async function openWindow($: EngineInterface): Promise<string> {
  // 平台说不上来时照样试，找不到 csc.exe 会说明原因。
  const platform = (await $.session.info().catch(() => undefined))?.platform
  if (platform !== undefined && platform !== 'windows' && platform !== 'unknown') {
    return '独立窗口目前只支持 Windows。'
  }
  try {
    await launchWindow($)
    // 不等下一次看，窗口一出来就有新的列表。
    kick?.()
    return WINDOW_OPENED
  } catch (error) {
    return `打开独立窗口失败：${messageOf(error)}。`
  }
}

export const register: Register = on => {
  on('session.start', async ($, e, next) => {
    const started = await next(e)
    await $.command.register({
      name: COMMAND,
      description: '打开会话看板：跨项目查看各会话在等你、在运行还是已完成',
    })
    await $.command.register({
      name: WINDOW_COMMAND,
      description: '在单独的窗口里打开会话看板',
    })

    let hasSucceeded = false
    let failures = 0
    /** 终端会话没有会话工具：读不到几次就不再读，只用桌面会话写的快照。 */
    let canPoll = true
    let isBusy = false
    let isKickPending = false
    let settle: Timer | undefined
    let following: Timer | undefined
    /** 自己读的列表最多可以多旧；每次读完算一次，到时间就直接读。 */
    let ownFresh = BUSY_FRESH_MS

    /**
     * 看一次本地文件，决定要不要读会话列表；窗口开着时给 peers 文件续上。看完再定下一次。
     * isKick 表示本会话状态刚变，或者刚打开窗口：有人用得上列表就马上读。
     */
    const tick = async (isKick: boolean): Promise<void> => {
      if (isBusy) {
        isKickPending ||= isKick
        return
      }
      isBusy = true
      let wait = TICK_MS
      try {
        const now = await $.clock.now()
        // 本会话的 id 用来写 peers 文件、不提示自己；每个会话启动后读一次。
        if (selfReadAt === 0 && canPoll && (await isOnDesktop($))) await readSelf($, now)
        const isPane = await isPaneShown($)
        if (isPane) wait = PANE_TICK_MS
        const isWindow = await isWindowOpen($, now)
        // 读文件而不是 stars 原子：会话刚启动、还没用上任何列表时原子是空的，窗口里点的关注也只在文件里。
        // 窗口里还能关注别的工具的会话，id 前面带工具名和冒号；会话列表里没有它们，不用为它们读。
        const hasStars = (await loadStars($)).some(id => !id.includes(':'))
        if (isPane || isWindow || hasStars) {
          const latest = await latestSnapshot($)
          // 面板和关注提醒用别的会话读到的列表就行；只有独立窗口开着时它自己会读，本会话不用跟着更新。
          if (isPane || hasStars) await adopt($, latest)
          if (canPoll) wait = Math.min(wait, await poll(latest, now, isKick, isPane || isWindow))
        }
        if (!isWindow) ignoreStops()
        else if (now + wait - peerWrittenAt > PEER_HEARTBEAT_MS) await publishLive($)
      } catch (error) {
        $.ui.toast(`会话看板出错：${messageOf(error)}`)
      } finally {
        isBusy = false
        following?.cancel()
        following = $.clock.after(wait, () => void tick(false))
        if (isKickPending) {
          isKickPending = false
          void tick(true)
        }
      }
    }

    /**
     * 到时间了就由本会话读一次会话列表；返回最晚多久以后要再看。
     * 最新的列表是别的会话读的，要比自己读的多等 TAKEOVER_MS，所以平时只有一个会话在读，其他会话都用它的快照。
     * 该接手的时间不告诉调用的地方：大家都掐着同一个时刻看，会一起接手。
     * isShown 表示独立窗口或面板开着；都没开时只为关注提醒读。
     */
    const poll = async (
      latest: LatestSnapshot | undefined,
      now: number,
      isKick: boolean,
      isShown: boolean,
    ): Promise<number> => {
      const { writer } = await pluginData($)
      const isOwn = latest === undefined || latest.name === `${writer}.json`
      const age = now - Math.max(polledAt, (latest?.snapshot.requestedAt ?? 0) + (isOwn ? 0 : TAKEOVER_MS))
      if (!isKick) {
        let fresh = IDLE_FRESH_MS
        if (isShown && isOwn) fresh = ownFresh
        // 按最勤的算都没到时间，就不用去看哪些会话跑着本插件。
        else if (isShown) fresh = age < BUSY_FRESH_MS ? BUSY_FRESH_MS : await freshnessOf($, latest?.snapshot.rows ?? [], now)
        if (age < fresh) return isOwn ? fresh - age : TICK_MS
      }
      if (await refresh($)) {
        hasSucceeded = true
        failures = 0
        // 断网时要等十来秒才有结果，不能让别的都等着它；没读成就等下次，窗口上留着上次的。
        void refreshQuota($, now).catch(() => undefined)
      } else if (!hasSucceeded && !(await isOnDesktop($)) && ++failures >= GIVE_UP_AFTER) {
        canPoll = false
      }
      if (!isShown) return IDLE_FRESH_MS
      ownFresh = await freshnessOf($, ownSnapshot.rows, now)
      return ownFresh
    }

    kick = () => {
      settle?.cancel()
      settle = $.clock.after(STATE_SETTLE_MS, () => void tick(true))
    }
    following = $.clock.after(FIRST_TICK_MS, () => void tick(false))

    return started
  })

  // 本会话开始干活、停下来等你或做完时：本会话那一行要重读，有人在看就马上读一次。
  on('session.state', (_, e, next) => {
    isSelfStale = true
    kick?.()
    return next(e)
  })

  // 本会话主循环的动态写进 peers 文件：开始一轮、模型说了一段话、调用工具、这一轮结束。
  // 子代理（agentId）里的事不单独显示，主循环那边是“正在交给子代理”。
  on('turn.start', async ($, e, next) => {
    const started = await next(e)
    if (e.agentId === undefined) {
      live.turnId = e.turnId
      live.activity = '正在思考'
      // 上一轮的回复到这里为止：这一轮要是没说话就结束了（出错、被停下），不能把旧的那句当成这一轮的结果。
      live.answer = ''
      publishSoon($)
    }
    return started
  })

  on('turn.step', async function* ($, e, next) {
    const step = yield* next(e)
    if (e.agentId === undefined && live.turnId !== null) {
      const said = oneLine(step.answer)
      if (said !== '') setActivity($, said)
    }
    return step
  })

  on('tool.call', async ($, e, next) => {
    if (e.agentId !== undefined || live.turnId === null) return next(e)
    const doing = describeTool(e, false)
    if (doing === null) return next(e)
    setActivity($, doing)
    const settle = (text: string | null) => {
      if (text !== null && live.turnId !== null) setActivity($, text)
    }
    const what = doing.replace(/^正在/, '')
    const result = await next(e).catch((error: unknown) => {
      settle(`失败 · ${what}`)
      throw error
    })
    if (result.deny !== undefined) settle(`被拒绝 · ${what}`)
    else settle(result.isError === true ? `失败 · ${what}` : describeTool(e, true))
    return result
  })

  on('turn.complete', async ($, e, next) => {
    const ended = await next(e)
    if (e.agentId === undefined && e.turnId === live.turnId) {
      live.turnId = null
      live.activity = ''
      live.answer = oneLine(e.answer)
      ignoreStops()
      publishSoon($)
    }
    return ended
  })

  // 会话结束时删掉自己的 peers 文件，窗口不再把它当成能停止的会话。
  on('session.end', async ($, e, next) => {
    publishTimer?.cancel()
    ignoreStops()
    if (selfId !== undefined) {
      const id = selfId
      await pluginData($)
        .then(({ dir }) => $.fs.remove(`${dir}/${PEERS_DIR}/${fileKey(id)}.json`))
        .catch(() => undefined)
    }
    return next(e)
  })

  on('command.run', { command: COMMAND }, async $ => {
    await $.ui.open({ id: PANE, title: TITLE })
    void refresh($)
    return { text: '会话看板已打开。' }
  })

  on('command.run', { command: WINDOW_COMMAND }, async $ => ({ text: await openWindow($) }))

  on('ui.render', { component: 'Pane', requestId: PANE }, async ($, e) => {
    const { Box, Text, Button } = $.ui.resolve(e)
    const board = await read($, data)
    const mode = await read($, filter)
    const starred = new Set(await read($, stars))
    const now = await $.clock.now()

    const groups = selectGroups(board.rows, mode, starred, now)
    const notice =
      board.error !== null ? (
        <Text color="error" wrap="end">{`读取会话失败：${board.error}`}</Text>
      ) : board.fetchedAt === 0 ? (
        <Text dimColor>正在读取会话…</Text>
      ) : groups.length === 0 ? (
        <Text dimColor>{mode === 'all' ? '24 小时内没有会话' : '没有关注的会话'}</Text>
      ) : null
    // 面板和小组件共用一种紧凑行：一行一个会话，标题过长时截断，运行中以外的行靠右写多久以前。
    // 小组件里点击不一定传得到插件，所以那里只画文字，不画关注和跳转按钮。
    const isWidget = e.props.placement === 'widget'
    const listRow = (row: BoardRow) => {
      const label = (
        <Text wrap="end">
          {row.title}
          <Text dimColor>{` ${row.project}`}</Text>
        </Text>
      )
      return (
        <Box key={`row-${row.id}`} flexDirection="row" gap={1}>
          {isWidget ? null : (
            <Button
              key={`star-${row.id}`}
              plain
              label={starred.has(row.id) ? '★' : '☆'}
              onPress={() => toggleStar($, row.id)}
            />
          )}
          <Box flexGrow={1} flexShrink={1} minWidth={0}>
            {isWidget ? (
              label
            ) : (
              <Button key={`open-${row.id}`} plain onPress={() => openSession($, row)}>
                {label}
              </Button>
            )}
          </Box>
          {groupOf(row) === 'running' ? null : <Text dimColor>{ago(now - row.lastActivityAt)}</Text>}
        </Box>
      )
    }
    const heading = (one: ShownGroup) => (
      <Text key={`heading-${one.group}`} weight="semibold">
        {`${headingOf(one.group, mode)}（${one.total}）`}
      </Text>
    )

    if (isWidget) {
      const room = e.props.scroll.bodyRows - (notice === null ? 0 : 1)
      const fitted = fitWidget(groups, room)
      return (
        <Box flexDirection="column">
          {notice}
          {fitted.groups.map(one => (
            <Box key={`group-${one.group}`} flexDirection="column">
              {heading(one)}
              {one.rows.map(listRow)}
            </Box>
          ))}
          {fitted.hidden > 0 && room > 0 ? (
            <Text dimColor>{fitted.groups.length > 0 ? `还有 ${fitted.hidden} 个` : `共 ${fitted.hidden} 个会话`}</Text>
          ) : null}
        </Box>
      )
    }

    return (
      <Box flexDirection="column">
        <Box flexDirection="row" flexWrap="wrap" gap={1}>
          <Button
            key="mode-all"
            variant={mode === 'all' ? 'primary' : 'secondary'}
            onPress={() => update($, filter, () => 'all' as BoardFilter)}
          >
            全部
          </Button>
          <Button
            key="mode-starred"
            variant={mode === 'starred' ? 'primary' : 'secondary'}
            onPress={() => update($, filter, () => 'starred' as BoardFilter)}
          >
            只看关注
          </Button>
          <Button key="refresh" onPress={() => refresh($)}>
            刷新
          </Button>
          <Button
            key="window"
            onPress={async () => {
              const text = await openWindow($)
              if (text !== WINDOW_OPENED) $.ui.toast(text)
            }}
          >
            独立窗口
          </Button>
        </Box>
        {notice}
        {groups.map(one => (
          <Box key={`group-${one.group}`} flexDirection="column" marginTop={1}>
            {heading(one)}
            {one.rows.map(listRow)}
            {one.total > one.rows.length ? <Text dimColor>{`还有 ${one.total - one.rows.length} 个`}</Text> : null}
          </Box>
        ))}
      </Box>
    )
  })
}
