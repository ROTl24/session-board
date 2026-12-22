// 演示用的模拟数据：按插件写给独立窗口的格式（board.json、stars.json、peers/*.json）生成，
// 再按 Claude Code 会话记录的格式写一个 projects/demo.jsonl，窗口从里面数 token 用量（启动时用 --projects 指到这里）。
// 截图和录屏都用它，不碰真实的插件数据目录。时间按写入那一刻往前推，相对时间（“2 分钟前”）不会随运行日期变。
// 用法：node data.js <数据目录> <场景>
const fs = require('fs')
const path = require('path')
const os = require('os')

const MINUTE = 60_000
const HOUR = 60 * MINUTE

/**
 * 一个会话：ago 是最后活动离现在多久；peer 是它自己的插件写的实时动态（没有就是没装插件的会话）。
 * peer.activity 只在 running 时显示；answer 是最近一轮回复的第一行。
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
    id: 'demo-gateway',
    title: '排查 WebSocket 断线重连死循环',
    project: 'realtime-gateway',
    mark: 'failed',
    ago: 5 * MINUTE,
    peer: { running: false, answer: 'API 返回 529 Overloaded' },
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
    title: '优化首屏字体预加载',
    project: 'design-system',
    mark: 'idle',
    ago: 38 * MINUTE,
  },
  {
    id: 'demo-ci',
    title: '配置 CI 依赖缓存',
    project: 'infra-scripts',
    mark: 'idle',
    ago: 2 * HOUR,
    starred: true,
  },
  {
    id: 'demo-flags',
    title: '清理旧版特性开关',
    project: 'web-console',
    mark: 'idle',
    ago: 5 * HOUR,
  },
]

/** 今天早些时候用掉的 token，和有会话在运行时刚刚用掉的（窗口按最近 2 分钟的请求算速度，越近的算得越重）。 */
const USED = { input_tokens: 3_180, cache_creation_input_tokens: 11_640_000, cache_read_input_tokens: 268_300_000, output_tokens: 2_150_000 }
const USED_NOW = { input_tokens: 40, cache_creation_input_tokens: 210_000, cache_read_input_tokens: 4_960_000, output_tokens: 64_000 }

const pick = (...ids) => SESSIONS.filter(s => ids.includes(s.id))
const stop = s => ({ ...s, mark: 'idle', isRunning: false, peer: s.peer && { ...s.peer, running: false } })

/** 每个场景：会话列表，以及快照写于多久以前（超过一分钟窗口就当数据过期）。 */
const SCENARIOS = {
  // 完整窗口、浮窗的默认样子：各个分组都有。
  main: () => ({ sessions: SESSIONS }),
  // 只看关注，并且没有开着的会话在更新快照。
  stale: () => ({ sessions: SESSIONS, writtenAgo: 6 * MINUTE }),
  // 插件还没写过快照。
  empty: () => null,
  // 浮窗收起时除了有人等你（main），还有都在运行、全部停下两种样子。
  running: () => ({ sessions: pick('demo-orders', 'demo-release', 'demo-fonts', 'demo-ci') }),
  calm: () => ({ sessions: pick('demo-fonts', 'demo-ci', 'demo-flags').concat(pick('demo-orders').map(stop)) }),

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

/** 会话记录里带用量的一行。 */
function usageLine(id, at, usage) {
  return `${JSON.stringify({ type: 'assistant', timestamp: new Date(at).toISOString(), message: { id, usage } })}\n`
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
  const homeData = path.join(os.homedir(), '.claude')
  const claude = fs.existsSync(homeData) ? fs.realpathSync(homeData) : path.join(fs.realpathSync(os.homedir()), '.claude')
  const relative = path.relative(claude, dir)
  if (relative === '' || (!relative.startsWith(`..${path.sep}`) && relative !== '..' && !path.isAbsolute(relative))) {
    throw new Error('模拟数据不能写入真实 Claude 配置或数据目录')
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
  for (const file of ['board.json', 'stars.json']) {
    const target = path.join(dir, file)
    if (fs.existsSync(target) && !fs.lstatSync(target).isFile()) throw new Error(`模拟数据文件不是普通文件：${file}`)
  }
  const peers = path.join(dir, 'peers')
  const oldPeers = []
  if (fs.existsSync(peers)) {
    if (!fs.lstatSync(peers).isDirectory() || fs.lstatSync(peers).isSymbolicLink()) throw new Error('peers 不是普通目录')
    const names = new Set(SESSIONS.map(s => `${s.id}.json`))
    for (const entry of fs.readdirSync(peers, { withFileTypes: true })) {
      if (!entry.isFile() || !names.has(entry.name)) throw new Error(`peers 中存在非模拟数据：${entry.name}`)
      oldPeers.push(path.join(peers, entry.name))
    }
  }
  const projects = path.join(dir, 'projects')
  if (fs.existsSync(projects)) {
    if (!fs.lstatSync(projects).isDirectory() || fs.lstatSync(projects).isSymbolicLink()) throw new Error('projects 不是普通目录')
    for (const entry of fs.readdirSync(projects, { withFileTypes: true })) {
      if (!entry.isFile() || entry.name !== 'demo.jsonl') throw new Error(`projects 中存在非模拟数据：${entry.name}`)
    }
  }
  if (!owned) fs.writeFileSync(marker, 'session-board-demo-v1\n', { flag: 'wx' })
  fs.mkdirSync(projects, { recursive: true })
  const running = Boolean(scenario) && !scenario.writtenAgo && scenario.sessions.some(s => s.isRunning)
  fs.writeFileSync(
    path.join(projects, 'demo.jsonl'),
    // 刚过零点时，早些时候那一笔也要算在今天。
    usageLine('demo-used', Math.max(new Date(now).setHours(0, 0, 0, 0), now - 10 * MINUTE), USED) +
      (running ? usageLine('demo-used-now', now, USED_NOW) : ''),
  )
  if (!scenario) {
    for (const file of ['board.json', 'stars.json']) fs.rmSync(path.join(dir, file), { force: true })
    for (const file of oldPeers) fs.unlinkSync(file)
    return
  }

  const writtenAt = now - (scenario.writtenAgo ?? 0)
  writeJson(path.join(dir, 'board.json'), {
    version: 1,
    writtenAt,
    checkedAt: writtenAt,
    error: null,
    rows: scenario.sessions.map(s => ({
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
    scenario.sessions.filter(s => s.starred).map(s => s.id),
  )
  for (const s of scenario.sessions) {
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
  const activePeers = new Set(scenario.sessions.filter(s => s.peer).map(s => path.join(peers, `${s.id}.json`)))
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
