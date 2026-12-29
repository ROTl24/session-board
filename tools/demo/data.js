// 演示用的模拟数据：Claude 的会话按插件写给独立窗口的格式（board.json、stars.json、peers/*.json、quota.json）生成，
// 过去每天的 token、攒的卡和贴纸写成窗口自己存的 usage-days.json、cards.json，今天的 token 写成 Claude Code 的会话记录 projects/demo.jsonl；
// home 是一个假的用户目录，里面是 Codex、OpenCode、Antigravity 自己的库和记录。启动窗口时用 --projects 和 --home 指到这里。
// 截图和录屏都用它，不碰真实的数据目录。时间按写入那一刻往前推，相对时间（“2 分钟前”）不会随运行日期变。
// 用法：node data.js <数据目录> <场景>（Node.js 22.13 以上，要用自带的 node:sqlite）
const fs = require('fs')
const path = require('path')
const os = require('os')
const { DatabaseSync } = require('node:sqlite')

const MINUTE = 60_000
const HOUR = 60 * MINUTE
const DAY = 24 * HOUR

/**
 * 一个会话：tool 是哪个工具的，没写就是 Claude；ago 是最后活动离现在多久；peer 是它自己的插件写的实时动态
 * （没有就是没装插件的会话）。peer.activity 只在 running 时显示；answer 是最近一轮回复的第一行，别的工具也用它。
 * 别的工具要它的程序真的开着才算运行中，所以这里运行中的都是 Claude 的。
 */
const SESSIONS = [
  {
    id: 'demo-billing',
    title: '重构支付回调幂等校验',
    project: 'billing-api',
    mark: 'needs_input',
    ago: 2 * MINUTE,
    starred: true,
    peer: { running: false, answer: '要保留旧的回调签名兼容吗？' },
  },
  {
    id: 'demo-users',
    tool: 'codex',
    title: '拆分用户服务的鉴权模块',
    project: 'user-service',
    mark: 'needs_input',
    ago: 6 * MINUTE,
    peer: { answer: 'v1 接口要一起删掉吗？' },
  },
  {
    id: 'demo-gateway',
    tool: 'codex',
    title: '排查 WebSocket 断线重连死循环',
    project: 'realtime-gateway',
    mark: 'failed',
    ago: 5 * MINUTE,
    peer: { answer: '重试 5 次后仍然返回 503' },
  },
  {
    id: 'demo-auth',
    title: '补充权限中间件单元测试',
    project: 'web-console',
    mark: 'unread',
    ago: 10_000,
    starred: true,
    peer: { running: false, answer: '已完成 14 个单元测试，全部通过。' },
  },
  {
    id: 'demo-orders',
    title: '迁移订单表慢查询索引',
    project: 'order-service',
    mark: 'working',
    isRunning: true,
    ago: 20_000,
    starred: true,
    peer: { running: true, activity: '已搜索“idx_orders_created_at”' },
  },
  {
    id: 'demo-release',
    title: '整理 v2.4 发版变更清单',
    project: 'docs-site',
    mark: 'working',
    isRunning: true,
    ago: 40_000,
    peer: { running: true, activity: '已读 CHANGELOG.md' },
  },
  {
    id: 'demo-fonts',
    tool: 'opencode',
    title: '优化首屏字体预加载',
    project: 'design-system',
    mark: 'idle',
    ago: 38 * MINUTE,
  },
  {
    id: 'demo-ci',
    tool: 'codex',
    title: '配置 CI 依赖缓存',
    project: 'infra-scripts',
    mark: 'idle',
    ago: 2 * HOUR,
    starred: true,
  },
  {
    id: 'demo-flags',
    tool: 'antigravity',
    title: '清理旧版特性开关',
    project: 'web-console',
    mark: 'idle',
    ago: 5 * HOUR,
  },
]

/** 各工具今天早些时候用掉的 token，和有会话在运行时 Claude 刚刚用掉的（窗口按最近 2 分钟的请求算速度，越近的算得越重）。 */
const USED = {
  claude: { input: 3_180, cacheWrite: 9_640_000, cacheRead: 188_300_000, output: 1_850_000 },
  codex: { input: 2_180_000, cacheWrite: 0, cacheRead: 68_200_000, output: 620_000 },
  opencode: { input: 410_000, cacheWrite: 0, cacheRead: 10_500_000, output: 90_000 },
}
const USED_NOW = { input: 40, cacheWrite: 210_000, cacheRead: 4_960_000, output: 64_000 }

/** 抽到过的贴纸，window/Cards.cs 里的 Key。 */
const OWNED = [
  'hourglass', 'hand', 'stool', 'coffee', 'noodles', 'parrot', 'plaster', 'doll', 'lens', 'duck', 'ladybug', 'cube', 'chameleon', 'snail', 'clock',
  'goldfish', 'wok', 'disco', 'mushroom', 'poop', 'dice', 'owl', 'extinguisher', 'car', 'pillow',
]

const pick = (...ids) => SESSIONS.filter(s => ids.includes(s.id))
const stop = s => ({ ...s, mark: 'idle', isRunning: false, peer: s.peer && { ...s.peer, running: false } })

/**
 * 每个场景：会话列表，快照写于多久以前（超过一分钟窗口就当数据过期），以及攒的卡：ready 是能抽几张，
 * saved 是下一张攒了几成，stuck 是贴在浮窗上的贴纸。没写 cards 就是能抽 2 张、什么都没贴。
 */
const SCENARIOS = {
  // 完整窗口、浮窗的默认样子：各个分组都有。
  main: () => ({ sessions: SESSIONS }),
  // 抽到的贴纸贴在浮窗上。
  sticker: () => ({ sessions: SESSIONS, cards: { ready: 2, saved: 0, stuck: 'duck' } }),
  // 只看关注，并且没有开着的会话在更新快照。
  stale: () => ({ sessions: SESSIONS, writtenAgo: 6 * MINUTE }),
  // 插件还没写过快照。
  empty: () => null,
  // 浮窗收起时除了有人等你（main），还有都在运行、全部停下两种样子。
  running: () => ({ sessions: pick('demo-orders', 'demo-release', 'demo-fonts', 'demo-ci'), cards: { ready: 0, saved: 0.6 } }),
  calm: () => ({
    sessions: pick('demo-fonts', 'demo-ci', 'demo-flags').concat(pick('demo-orders').map(stop)),
    cards: { ready: 0, saved: 0.3 },
  }),

  // 录屏的几个时刻：权限测试那个会话从运行到做完，另外两个会话的动态在变。
  'live-0': () => ({
    sessions: live({
      'demo-auth': { mark: 'working', isRunning: true, ago: 0, peer: { running: true, activity: '正在运行命令：pnpm test auth' } },
      'demo-orders': { peer: { running: true, activity: '正在思考' } },
    }),
  }),
  'live-1': () => ({
    sessions: live({
      'demo-orders': { peer: { running: true, activity: '已搜索“idx_orders_created_at”' } },
    }),
  }),
  'live-2': () => ({
    sessions: live({
      'demo-orders': { peer: { running: true, activity: '正在运行命令：EXPLAIN ANALYZE …' } },
      'demo-release': { peer: { running: true, activity: '正在编辑 docs/releases/v2.4.md' } },
    }),
  }),
}

/** 在默认数据上改几个会话。 */
function live(changes) {
  return SESSIONS.map(s => {
    const c = changes[s.id]
    return c ? { ...s, ...c, peer: c.peer ? { ...s.peer, ...c.peer } : s.peer } : s
  })
}

function writeJson(file, value) {
  fs.mkdirSync(path.dirname(file), { recursive: true })
  // 先写临时文件再改名，窗口不会读到写了一半的文件（和插件的写法一样）。
  const tmp = `${file}.${process.pid}.tmp`
  fs.writeFileSync(tmp, JSON.stringify(value, null, 2))
  fs.renameSync(tmp, file)
}

/** Claude Code 会话记录里带用量的一行。 */
function usageLine(id, at, used) {
  const usage = { input_tokens: used.input, cache_creation_input_tokens: used.cacheWrite, cache_read_input_tokens: used.cacheRead, output_tokens: used.output }
  return `${JSON.stringify({ type: 'assistant', timestamp: new Date(at).toISOString(), message: { id, usage } })}\n`
}

/** 本地时间的哪一天，窗口存的文件里都这样写。 */
function dayName(d) {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

/** 窗口自己存的 cards.json。用掉的 token 写得很多：窗口真的开起来时只往上加，不会照模拟的用量改掉它。 */
function cardsFile(now, { ready, saved, stuck = null }) {
  const step = 500_000_000
  return {
    version: 1,
    since: dayName(new Date(now)),
    before: 0,
    most: Math.round((60 + saved) * step),
    drawn: 70 - ready,
    sincePurple: 3,
    sinceTop: 41,
    spare: { 白: 1, 绿: 2 },
    owned: OWNED,
    due: [],
    stuck,
  }
}

/** 下一个星期几（0 是周日）的几点整。 */
function nextWeekday(now, weekday, hour) {
  const at = new Date(now)
  at.setHours(hour, 0, 0, 0)
  at.setDate(at.getDate() + ((weekday - at.getDay() + 7) % 7))
  return at.getTime() > now ? at.getTime() : at.getTime() + 7 * DAY
}

/** 过去一年每天的 token，写成 usage-days.json 的样子。数是编的，种子固定，每次都一样：周末少，越往后越多。 */
function usageDays(now) {
  let seed = 20261224
  const random = () => {
    seed = (seed + 0x6d2b79f5) | 0
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed)
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t
    return ((t ^ (t >>> 14)) >>> 0) / 2 ** 32
  }
  const date = back => {
    const d = new Date(now)
    d.setDate(d.getDate() - back)
    return d
  }
  const tools = { claude: {}, codex: {}, opencode: {} }
  let busy = 0.6
  for (let back = 370; back > 0; back--) {
    const day = date(back)
    const [a, b, c] = [random(), random(), random()]
    if (day.getDay() === 1) busy = 0.55 * busy + 0.45 * (0.1 + 1.5 * a * a)
    const pace = (0.4 + 0.6 * (1 - back / 370)) * busy
    const weekend = day.getDay() === 0 || day.getDay() === 6
    const total = 1e8 * pace * (weekend ? (a < 0.55 ? 0 : 2.2 * b) : a < 0.05 ? 0 : 2.4 + 6.4 * b + (c > 0.94 ? 6 : 0))
    if (total === 0) continue
    const codex = Math.round(total * (0.12 + 0.24 * c))
    const opencode = c > 0.55 ? Math.round(total * 0.05) : 0
    tools.claude[dayName(day)] = Math.round(total) - codex - opencode
    tools.codex[dayName(day)] = codex
    if (opencode > 0) tools.opencode[dayName(day)] = opencode
  }
  const through = dayName(date(1))
  return { version: 1, ...Object.fromEntries(Object.entries(tools).map(([tool, days]) => [tool, { through, days }])) }
}

/** 重建一个库里的几张表：每张给出各列（名字和类型）和各行。 */
function writeTables(file, tables) {
  fs.mkdirSync(path.dirname(file), { recursive: true })
  const db = new DatabaseSync(file)
  db.exec('BEGIN')
  for (const [table, columns, rows] of tables) {
    const names = columns.map(column => column.split(' ')[0])
    db.exec(`DROP TABLE IF EXISTS ${table}; CREATE TABLE ${table} (${columns.join(', ')})`)
    const insert = db.prepare(`INSERT INTO ${table} (${names.join(', ')}) VALUES (${names.map(() => '?').join(', ')})`)
    for (const row of rows) insert.run(...names.map(column => row[column] ?? null))
  }
  db.exec('COMMIT')
  db.close()
}

/** 按 Codex、OpenCode、Antigravity 各自的格式，把它们的会话和用量写进假的用户目录。sessions 是空的时候等于没用过这些工具。 */
function writeTools(home, sessions, now, usedAt) {
  const of = tool => sessions.filter(s => s.tool === tool)
  const folder = s => `D:\\code\\${s.project}`

  const codex = path.join(home, '.codex')
  const failed = s => s.mark === 'failed'
  writeTables(path.join(codex, 'state_1.sqlite'), [
    [
      'threads',
      ['id TEXT', 'title TEXT', 'name TEXT', 'preview TEXT', 'cwd TEXT', 'updated_at_ms INTEGER', 'archived INTEGER', 'attached_thread_parent_id TEXT', 'source TEXT'],
      of('codex').map(s => ({ id: s.id, title: s.title, preview: s.title, cwd: folder(s), updated_at_ms: now - s.ago, archived: 0, source: 'vscode' })),
    ],
  ])
  writeTables(path.join(codex, 'thread_history_1.sqlite'), [
    [
      'thread_turns',
      ['thread_id TEXT', 'rollout_ordinal INTEGER', 'status TEXT', 'error_json TEXT', 'started_at INTEGER', 'completed_at INTEGER'],
      of('codex').map(s => ({
        thread_id: s.id,
        rollout_ordinal: 1,
        status: failed(s) ? 'failed' : 'completed',
        error_json: failed(s) ? JSON.stringify({ message: s.peer.answer }) : null,
        started_at: Math.floor((now - s.ago - 4 * MINUTE) / 1000),
        completed_at: Math.floor((now - s.ago) / 1000),
      })),
    ],
    [
      'thread_items',
      ['thread_id TEXT', 'rollout_ordinal INTEGER', 'item_type TEXT', 'item_json TEXT', 'created_at_ms INTEGER'],
      of('codex').map(s => ({
        thread_id: s.id,
        rollout_ordinal: 2,
        item_type: 'agentMessage',
        item_json: JSON.stringify({ text: s.peer?.answer ?? '', questions: s.mark === 'needs_input' ? [{ title: s.peer.answer }] : [] }),
        created_at_ms: now - s.ago,
      })),
    ],
  ])
  // 用量和剩余额度在会话记录里。文件名里要有建好的时间，窗口靠它认出分叉时抄来的记录。
  const tokens = { input_tokens: USED.codex.input + USED.codex.cacheRead, cached_input_tokens: USED.codex.cacheRead, cache_write_input_tokens: 0, output_tokens: USED.codex.output }
  const lines = [
    { type: 'token_usage_record', payload: { response_id: 'demo-used', usage: tokens } },
    {
      type: 'event_msg',
      payload: {
        type: 'token_count',
        info: { total_token_usage: tokens, last_token_usage: tokens },
        rate_limits: {
          primary: { used_percent: 38, window_minutes: 300, resets_at: Math.ceil((now + 100 * MINUTE) / (10 * MINUTE)) * 600 },
          secondary: { used_percent: 29, window_minutes: 7 * 24 * 60, resets_at: nextWeekday(now, 5, 20) / 1000 },
        },
      },
    },
  ]
  fs.mkdirSync(path.join(codex, 'sessions'), { recursive: true })
  fs.writeFileSync(
    path.join(codex, 'sessions', 'rollout-2026-01-01T00-00-00-demo.jsonl'),
    of('codex').length > 0 ? lines.map(line => `${JSON.stringify({ timestamp: new Date(usedAt).toISOString(), ...line })}\n`).join('') : '',
  )

  writeTables(path.join(home, '.local', 'share', 'opencode', 'opencode.db'), [
    [
      'session_v2',
      ['id TEXT', 'parent_id TEXT', 'directory TEXT', 'title TEXT', 'time_updated INTEGER', 'time_archived INTEGER', 'time_busy INTEGER', 'time_idle INTEGER', 'time_viewed INTEGER', 'idle_outcome TEXT'],
      of('opencode').map(s => ({
        id: s.id,
        directory: folder(s),
        title: s.title,
        time_updated: now - s.ago,
        time_busy: now - s.ago - 3 * MINUTE,
        time_idle: now - s.ago,
        time_viewed: now - s.ago + MINUTE,
        idle_outcome: 'succeeded',
      })),
    ],
    [
      'session_message',
      ['id TEXT', 'session_id TEXT', 'type TEXT', 'seq INTEGER', 'time_created INTEGER', 'data TEXT'],
      of('opencode').map(s => ({
        id: `${s.id}-used`,
        session_id: s.id,
        type: 'assistant',
        seq: 1,
        time_created: usedAt,
        data: JSON.stringify({
          time: { created: usedAt, completed: usedAt },
          tokens: { input: USED.opencode.input, output: USED.opencode.output, reasoning: 0, cache: { read: USED.opencode.cacheRead, write: USED.opencode.cacheWrite } },
        }),
      })),
    ],
    ['session_part', ['message_id TEXT', 'type TEXT', 'ordinal INTEGER', 'data TEXT', 'time_updated INTEGER'], []],
  ])

  writeTables(path.join(home, '.gemini', 'antigravity', 'conversation_summaries.db'), [
    [
      'conversation_summaries',
      ['conversation_id TEXT', 'title TEXT', 'preview TEXT', 'status TEXT', 'source TEXT', 'workspace_uris TEXT', 'last_modified_time TEXT', 'last_user_input_time TEXT', 'has_waiting_steps INTEGER', 'parent_conversation_id TEXT'],
      of('antigravity').map(s => ({
        conversation_id: s.id,
        title: s.title,
        status: 'CASCADE_RUN_STATUS_IDLE',
        workspace_uris: JSON.stringify([`file:///d%3A/code/${s.project}`]),
        last_modified_time: new Date(now - s.ago).toISOString(),
        last_user_input_time: new Date(now - s.ago - 5 * MINUTE).toISOString(),
        has_waiting_steps: 0,
      })),
    ],
  ])
}

function write(dir, name) {
  if (!Object.prototype.hasOwnProperty.call(SCENARIOS, name)) throw new Error(`没有这个场景：${name}。可选：${Object.keys(SCENARIOS).join('、')}`)
  const scenario = SCENARIOS[name]()
  const now = Date.now()
  // 新目录必须为空；已有数据只允许改写本工具标记过的目录。先校验完整写入范围，再改任何数据。
  dir = path.resolve(dir)
  if (fs.existsSync(dir) && fs.lstatSync(dir).isSymbolicLink()) throw new Error('模拟数据目录不能是链接')
  let parent = dir
  while (!fs.existsSync(parent)) {
    const next = path.dirname(parent)
    if (next === parent) throw new Error('模拟数据目录所在的磁盘不存在或不可访问')
    parent = next
  }
  dir = path.resolve(fs.realpathSync(parent), path.relative(parent, dir))
  // 后一个是单独安装的窗口的数据目录：平白多出它来，用户自己的窗口就会改用它。
  for (const name of ['.claude', '.session-board']) {
    const homeData = path.join(os.homedir(), name)
    const real = fs.existsSync(homeData) ? fs.realpathSync(homeData) : path.join(fs.realpathSync(os.homedir()), name)
    const relative = path.relative(real, dir)
    if (relative === '' || (!relative.startsWith(`..${path.sep}`) && relative !== '..' && !path.isAbsolute(relative))) {
      throw new Error('模拟数据不能写入真实的 Claude 配置或看板数据目录')
    }
  }
  fs.mkdirSync(dir, { recursive: true })
  const marker = path.join(dir, '.session-board-demo')
  const owned = fs.existsSync(marker)
  if (owned) {
    if (!fs.lstatSync(marker).isFile() || fs.readFileSync(marker, 'utf8') !== 'session-board-demo-v1\n') {
      throw new Error('模拟数据目录标记无效')
    }
  } else if (fs.readdirSync(dir).length !== 0) {
    throw new Error('拒绝覆盖非空目录：请指定新的模拟数据目录')
  }
  for (const name of ['snapshots', 'stars', 'requests-v2']) {
    if (fs.existsSync(path.join(dir, name))) throw new Error(`目录含窗口或插件写入的 ${name}：请使用新的模拟数据目录`)
  }
  for (const file of ['board.json', 'stars.json', 'quota.json', 'usage-days.json', 'cards.json']) {
    const target = path.join(dir, file)
    if (fs.existsSync(target) && !fs.lstatSync(target).isFile()) throw new Error(`模拟数据文件不是普通文件：${file}`)
  }
  for (const name of ['peers', 'projects', 'home']) {
    const target = path.join(dir, name)
    if (fs.existsSync(target) && (!fs.lstatSync(target).isDirectory() || fs.lstatSync(target).isSymbolicLink())) throw new Error(`${name} 不是普通目录`)
  }
  const peers = path.join(dir, 'peers')
  const oldPeers = []
  if (fs.existsSync(peers)) {
    const names = new Set(SESSIONS.map(s => `${s.id}.json`))
    for (const entry of fs.readdirSync(peers, { withFileTypes: true })) {
      if (!entry.isFile() || !names.has(entry.name)) throw new Error(`peers 中存在非模拟数据：${entry.name}`)
      oldPeers.push(path.join(peers, entry.name))
    }
  }
  const projects = path.join(dir, 'projects')
  if (fs.existsSync(projects)) {
    for (const entry of fs.readdirSync(projects, { withFileTypes: true })) {
      if (!entry.isFile() || entry.name !== 'demo.jsonl') throw new Error(`projects 中存在非模拟数据：${entry.name}`)
    }
  }
  if (!owned) fs.writeFileSync(marker, 'session-board-demo-v1\n', { flag: 'wx' })
  fs.mkdirSync(projects, { recursive: true })
  const running = Boolean(scenario) && !scenario.writtenAgo && scenario.sessions.some(s => s.isRunning)
  // 刚过零点时，早些时候那一笔也要算在今天。
  const usedAt = Math.max(new Date(now).setHours(0, 0, 0, 0), now - 10 * MINUTE)
  fs.writeFileSync(path.join(projects, 'demo.jsonl'), usageLine('demo-used', usedAt, USED.claude) + (running ? usageLine('demo-used-now', now, USED_NOW) : ''))
  writeJson(path.join(dir, 'usage-days.json'), usageDays(now))
  writeTools(path.join(dir, 'home'), scenario ? scenario.sessions : [], now, usedAt)
  if (!scenario) {
    for (const file of ['board.json', 'stars.json', 'quota.json', 'cards.json']) fs.rmSync(path.join(dir, file), { force: true })
    for (const file of oldPeers) fs.unlinkSync(file)
    return
  }

  const writtenAt = now - (scenario.writtenAgo ?? 0)
  const claude = scenario.sessions.filter(s => !s.tool)
  writeJson(path.join(dir, 'quota.json'), {
    version: 1,
    at: writtenAt,
    windows: [
      { label: '5-hour limit', percentUsed: 16, resetsAt: new Date(Math.ceil((now + 3 * HOUR) / (10 * MINUTE)) * 10 * MINUTE).toISOString() },
      { label: 'Weekly · all models', percentUsed: 65, resetsAt: new Date(nextWeekday(now, 1, 9)).toISOString() },
      { label: 'Weekly · Fable', percentUsed: 42, resetsAt: new Date(nextWeekday(now, 1, 9)).toISOString() },
    ],
  })
  writeJson(path.join(dir, 'cards.json'), cardsFile(now, scenario.cards ?? { ready: 2, saved: 0 }))
  writeJson(path.join(dir, 'board.json'), {
    version: 1,
    writtenAt,
    checkedAt: writtenAt,
    error: null,
    rows: claude.map(s => ({
      id: s.id,
      title: s.title,
      project: s.project,
      isRunning: Boolean(s.isRunning),
      mark: s.mark,
      lastActivityAt: now - s.ago,
      link: `claude://claude.ai/claude-code-desktop/session/${s.id}`,
      starred: Boolean(s.starred),
    })),
  })
  writeJson(
    path.join(dir, 'stars.json'),
    scenario.sessions.filter(s => s.starred).map(s => (s.tool ? `${s.tool}:${s.id}` : s.id)),
  )
  for (const s of claude) {
    if (!s.peer) continue
    writeJson(path.join(dir, 'peers', `${s.id}.json`), {
      version: 2,
      id: s.id,
      // 过期的场景里各会话的插件也不在了。
      at: writtenAt,
      running: Boolean(s.peer.running),
      turnId: s.peer.running ? `demo-turn-${s.id}` : null,
      activity: s.peer.activity ?? '',
      answer: s.peer.answer ?? '',
    })
  }
  const activePeers = new Set(claude.filter(s => s.peer).map(s => path.join(peers, `${s.id}.json`)))
  for (const file of oldPeers) if (!activePeers.has(file)) fs.unlinkSync(file)
}

module.exports = { write, SCENARIOS }

if (require.main === module) {
  const [dir, name] = process.argv.slice(2)
  if (!dir || !name) {
    console.error(`用法：node data.js <数据目录> <场景>\n场景：${Object.keys(SCENARIOS).join('、')}`)
    process.exit(2)
  }
  write(path.resolve(dir), name)
}
