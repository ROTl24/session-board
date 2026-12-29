import type { On, ToolCallResult } from 'claude-code'
import { expect, mock, test } from 'claude-code/testing'
import type { Engine } from 'claude-code/testing'

import type { WriterSnapshot as BoardSnapshot, PeerSnapshot, SessionMark } from '../types'
import { fitWidget, parseSessions, snapshotOf } from '../hooks/register'
import type { ShownGroup } from '../hooks/register'
import IPC_CONTRACT from './ipc-contract'

const NOW = Date.parse('2026-11-20T10:00:00Z')
const MINUTE = 60_000

const PANE = {
  plugin: 'session-board',
  component: 'Pane',
  requestId: 'session-board',
  props: {
    title: '会话看板',
    isFocused: false,
    bodyColumns: 60,
    placement: 'dock',
    scroll: { offset: 0, bodyRows: 40 },
    view: {},
  },
} as const

type Fake = {
  id: string
  title: string
  cwd: string
  isRunning: boolean
  minutesAgo: number
  mark?: SessionMark
}

/** process.run 的假结果。 */
function ran(exitCode: number, { stdout = '', stderr = '' } = {}) {
  return {
    value: { exitCode, stdout, stderr, isStdoutTruncated: false, isStderrTruncated: false },
  }
}

function rawOf(s: Fake) {
  return {
    sessionId: s.id,
    title: s.title,
    cwd: s.cwd,
    isArchived: false,
    isRunning: s.isRunning,
    ...(s.mark === undefined ? {} : { state: s.mark }),
    lastActivityAt: new Date(NOW - s.minutesAgo * MINUTE).toISOString(),
    link: `claude://claude.ai/epitaxy/${s.id}`,
  }
}

function result(text: string, isError = false) {
  return { value: { isError, content: [{ type: 'text', text }] } }
}

/**
 * 假的会话管理工具：list_sessions 返回 sessions()，get_session("self") 返回 self()，get_usage 返回 usage()；
 * 没给 self 时 get_session 报错，看板就不列当前会话；没给 usage 时和旧版应用一样没有 get_usage。
 * usage 返回字符串时原样当作结果的文字。
 */
function sessionTool(on: On, sessions: () => Fake[], self?: () => Fake, usage?: () => unknown) {
  const calls: string[] = []
  on('mcp.call', async (_, e) => {
    calls.push(e.tool)
    if (e.tool === 'get_usage') {
      if (usage === undefined) return result('unknown tool get_usage', true)
      const value = await usage()
      return result(typeof value === 'string' ? value : JSON.stringify(value))
    }
    if (e.tool === 'get_session') {
      return self === undefined
        ? result('unknown session self', true)
        : result(JSON.stringify(rawOf(self())))
    }
    return result(JSON.stringify(sessions().map(rawOf)))
  })
  return calls
}

/**
 * 引擎会把路径解析成本机的绝对路径（Windows 上是 C:\data\…），交给 Windows 程序的参数用反斜杠，
 * 这里统一成 /data/…
 */
function plain(path: string): string {
  return path.replace(/\\/g, '/').replace(/^[A-Za-z]:/, '')
}

/** 插件 window/ 下的 C# 源文件、清单、图标、图和字体，读到的是一行假内容。 */
function sourceOf(path: string): string | undefined {
  const name = /\/window\/(\w+\.(?:cs|png|ttf)|app\.manifest|app\.ico)$/.exec(path)?.[1]
  return name === undefined ? undefined : `// ${name}\n`
}

/**
 * 插件数据目录和文件读写都替换掉，测试不碰真实的文件。
 * disk 是假的磁盘（键是 plain 过的路径），present 是一开始就在的文件；
 * mtimes 记文件的修改时间，写入和改名记成当时的时钟，没记的算 NOW；looks 依次记下看过、读过、写过哪些路径。
 * controls.isWindowOpen 为 true 时，独立窗口的 window.alive 一直是刚改过的；env 是环境变量，没列的算没设。
 */
function fakeFiles(
  on: On,
  present: Record<string, string> = {},
  now: () => number = () => NOW,
  env: Record<string, string> = {},
) {
  mock.env(on, env)
  const disk = new Map<string, string>(Object.entries(present))
  const renames: Array<[string, string]> = []
  /** 路径 → 还要拒绝几次写入、改名覆盖或者看它在不在（像 Windows 上别的程序正占着它）。 */
  const busy = new Map<string, number>()
  const isRefused = (path: string): boolean => {
    const refusals = busy.get(path) ?? 0
    if (refusals > 0) busy.set(path, refusals - 1)
    return refusals > 0
  }
  const removals: string[] = []
  const looks: string[] = []
  const mtimes = new Map<string, number>()
  const controls: {
    sessionId: string
    isWindowOpen: boolean
    beforeWrite?: (path: string, text: string) => void | Promise<void>
    beforeRename?: (from: string, to: string) => void | Promise<void>
    beforeRead?: (path: string, text: string) => void | Promise<void>
  } = { sessionId: 's1', isWindowOpen: false }
  on('process.hookEnv', () => ({
    value: { CLAUDE_PLUGIN_DATA: '/data', CLAUDE_CODE_SESSION_ID: controls.sessionId },
  }))
  on('fs.write', async (_, e) => {
    const path = plain(e.path)
    looks.push(path)
    await controls.beforeWrite?.(path, e.text)
    if (isRefused(path)) return { deny: `$.fs.write(${path}) failed: EPERM` }
    disk.set(path, e.text)
    mtimes.set(path, now())
    return { value: undefined }
  })
  on('fs.rename', async (_, e) => {
    const [from, to] = [plain(e.from), plain(e.to)]
    await controls.beforeRename?.(from, to)
    renames.push([from, to])
    if (isRefused(to)) return { deny: `$.fs.rename(${to}) failed: EPERM` }
    const text = disk.get(from)
    if (text === undefined) throw new Error(`ENOENT: no such file ${from}`)
    disk.delete(from)
    disk.set(to, text)
    mtimes.set(to, now())
    return { value: undefined }
  })
  on('fs.read', async (_, e) => {
    const path = plain(e.path)
    looks.push(path)
    const text = disk.get(path) ?? sourceOf(path)
    if (text === undefined) throw new Error(`ENOENT: no such file ${path}`)
    await controls.beforeRead?.(path, text)
    return { value: e.as === 'bytes' ? { base64: new TextEncoder().encode(text).toBase64() } : text }
  })
  on('fs.exists', (_, e) => {
    const path = plain(e.path)
    looks.push(path)
    if (isRefused(path)) return { deny: `$.fs.exists(${path}) failed: EPERM` }
    return { value: disk.has(path) || [...disk.keys()].some(file => file.startsWith(`${path}/`)) }
  })
  on('fs.stat', (_, e) => {
    const path = plain(e.path)
    looks.push(path)
    if (controls.isWindowOpen && path === '/data/window.alive') {
      return { value: { kind: 'file' as const, size: 0, mtimeMs: now(), isLink: false } }
    }
    const text = disk.get(path)
    if (text === undefined) return { deny: `$.fs.stat(${e.path}) failed: ENOENT` }
    return { value: { kind: 'file' as const, size: text.length, mtimeMs: mtimes.get(path) ?? NOW, isLink: false } }
  })
  on('fs.list', (_, e) => {
    looks.push(plain(e.path))
    const dir = `${plain(e.path).replace(/\/+$/, '')}/`
    const paths = [...disk.keys()].filter(path => path.startsWith(dir))
    // 和引擎一样：目录不存在是错误，不是空列表。
    if (paths.length === 0) return { deny: `$.fs.list(${e.path}) failed: ENOENT` }
    return {
      value: paths
        .filter(path => !path.slice(dir.length).includes('/'))
        .map(path => ({ name: path.slice(dir.length), kind: 'file' as const, size: disk.get(path)?.length ?? 0, mtimeMs: mtimes.get(path) ?? NOW, isLink: false })),
    }
  })
  on('fs.remove', (_, e) => {
    removals.push(plain(e.path))
    disk.delete(plain(e.path))
    return { value: undefined }
  })
  return { disk, renames, busy, removals, looks, mtimes, controls }
}

function setup(
  on: On,
  sessions: () => Fake[],
  {
    self,
    stars,
    present,
    usage,
  }: { self?: () => Fake; stars?: string[]; present?: Record<string, string>; usage?: () => unknown } = {},
) {
  const clock = mock.clock(on, { now: NOW })
  const files = fakeFiles(on, stars === undefined ? present : { ...present, '/data/stars.json': JSON.stringify(stars) }, () => clock.now())
  const calls = sessionTool(on, sessions, self, usage)
  return { clock, files, calls }
}

const RUNNING: Fake = {
  id: 'local_a',
  title: '修复示例页面',
  cwd: 'D:\\code\\example-app',
  isRunning: true,
  minutesAgo: 1,
  mark: 'working',
}
const WORKTREE: Fake = {
  id: 'local_b',
  title: '导入数据检查',
  cwd: 'D:\\code\\example-app\\.claude\\worktrees\\data-check-65acef',
  isRunning: false,
  minutesAgo: 5,
  mark: 'idle',
}
const OLD: Fake = {
  id: 'local_c',
  title: '两天前的问题',
  cwd: 'C:\\Users\\x\\AppData\\Local\\Claude-Data\\c\\scratch-workspaces\\1\\2\\scratch-1',
  isRunning: false,
  minutesAgo: 2 * 24 * 60,
  mark: 'idle',
}

test('看板分出运行中与 24 小时内停下的会话，每个界面都一样', async ($, on) => {
  setup(on, () => [RUNNING, WORKTREE, OLD])

  for (const surface of ['terminal', 'desktop'] as const) {
    const ui = await $.ui.mount({ ...PANE, surface })
    await ui.press({ key: 'refresh' })

    expect(await ui.find({ type: 'Text', text: /^运行中（1）$/ })).toBeDefined()
    expect(await ui.find({ type: 'Text', text: /^已停下 · 24 小时内（1）$/ })).toBeDefined()
    // worktree 会话记在仓库名下，所以两行都是 example-app
    expect(await ui.findAll({ type: 'Text', text: /^ example-app$/ })).toHaveLength(2)
    expect(await ui.find({ type: 'Text', text: /^5 分钟前$/ })).toBeDefined()
    // 两天前停下的不在「全部」视图里
    expect(await ui.find({ key: 'open-local_c' })).toBeUndefined()
    await ui.unmount()
  }
})

test('按应用的侧边栏标记分组：等你处理、出错、完成未读排在前面，空组不显示', async ($, on) => {
  setup(on, () => [
    { ...WORKTREE, id: 'local_w', title: '等批准', mark: 'needs_input', isRunning: true },
    { ...WORKTREE, id: 'local_f', title: '跑挂了', mark: 'failed' },
    { ...WORKTREE, id: 'local_d', title: '做完了', mark: 'unread' },
    WORKTREE,
  ])

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })

  const headings = (await ui.findAll({ type: 'Text', text: /（\d+）$/ })).map(one => one.text)
  expect(headings).toEqual([
    '等你处理（1）',
    '出错（1）',
    '完成未读（1）',
    '已停下 · 24 小时内（1）',
  ])
  expect(await ui.find({ type: 'Text', text: /^运行中/ })).toBeUndefined()
  await ui.unmount()
})

test('完成未读排在运行中前面，运行中的会话有新动静时不换位置', async ($, on) => {
  const first: Fake = { ...RUNNING, id: 'local_1', title: '先跑的', minutesAgo: 1 }
  const second: Fake = { ...RUNNING, id: 'local_2', title: '后跑的', minutesAgo: 3 }
  const done: Fake = { ...WORKTREE, id: 'local_d', title: '做完了', mark: 'unread' }
  let sessions: Fake[] = [first, second, done]
  setup(on, () => sessions)

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  const order = async () => {
    await ui.press({ key: 'refresh' })
    const labels = await ui.findAll({ type: 'Text', text: /^(先跑的|后跑的|做完了)/ })
    return labels.map(one => one.text.slice(0, 3))
  }
  expect(await order()).toEqual(['做完了', '先跑的', '后跑的'])

  sessions = [first, { ...second, minutesAgo: 0 }, done]
  expect(await order()).toEqual(['做完了', '先跑的', '后跑的'])

  // 停下来等过人、又跑起来的，算重新开始跑。
  sessions = [first, { ...second, mark: 'needs_input' }, done]
  expect(await order()).toEqual(['后跑的', '做完了', '先跑的'])
  sessions = [first, { ...second, minutesAgo: 0 }, done]
  expect(await order()).toEqual(['做完了', '后跑的', '先跑的'])
  await ui.unmount()
})

test('关注的会话等你处理、完成时弹提示，点标题跳转', async ($, on) => {
  let sessions: Fake[] = [RUNNING, WORKTREE]
  const { clock } = setup(on, () => sessions)
  const toasts: string[] = []
  on('ui.toast', (_, e) => {
    toasts.push(e.text)
    return { value: undefined }
  })
  const opened: string[][] = []
  on('process.run', (_, e) => {
    opened.push([...e.argv])
    return ran(1)
  })

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  await ui.press({ key: 'star-local_a' })
  expect((await ui.find({ key: 'star-local_a' }))?.props.label).toBe('★')

  sessions = [{ ...RUNNING, mark: 'needs_input' }, WORKTREE]
  await clock.advance(MINUTE)
  await ui.press({ key: 'refresh' })
  expect(await ui.find({ type: 'Text', text: /^等你处理（1）$/ })).toBeDefined()

  sessions = [{ ...RUNNING, isRunning: false, mark: 'unread', minutesAgo: 0 }, WORKTREE]
  await clock.advance(MINUTE)
  await ui.press({ key: 'refresh' })
  expect(await ui.find({ type: 'Text', text: /^完成未读（1）$/ })).toBeDefined()

  // 没关注的会话变化不提示
  expect(toasts).toEqual(['关注的会话「修复示例页面」在等你处理', '关注的会话「修复示例页面」已完成'])

  await ui.press({ key: 'open-local_a' })
  expect(opened).toEqual([['explorer.exe', 'claude://claude.ai/epitaxy/local_a']])
  await ui.unmount()
})

test('应用没给标记时，按是否在运行分组，停下时提示「已停下」', async ($, on) => {
  const plain = { ...RUNNING, mark: undefined }
  let sessions: Fake[] = [plain]
  const { clock } = setup(on, () => sessions, { stars: ['local_a'] })
  const toasts: string[] = []
  on('ui.toast', (_, e) => {
    toasts.push(e.text)
    return { value: undefined }
  })

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  expect(await ui.find({ type: 'Text', text: /^运行中（1）$/ })).toBeDefined()

  sessions = [{ ...plain, isRunning: false }]
  await clock.advance(MINUTE)
  await ui.press({ key: 'refresh' })
  expect(await ui.find({ type: 'Text', text: /^已停下 · 24 小时内（1）$/ })).toBeDefined()
  expect(toasts).toEqual(['关注的会话「修复示例页面」已停下'])
  await ui.unmount()
})

test('「只看关注」只列关注的会话，含 24 小时以前停下的', async ($, on) => {
  setup(on, () => [RUNNING, WORKTREE, OLD], { stars: ['local_c'] })

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  await ui.press({ key: 'mode-starred' })

  expect(await ui.find({ key: 'open-local_c' })).toBeDefined()
  expect(await ui.find({ key: 'open-local_a' })).toBeUndefined()
  expect(await ui.find({ key: 'open-local_b' })).toBeUndefined()
  expect(await ui.find({ type: 'Text', text: /^已停下（1）$/ })).toBeDefined()
  await ui.unmount()
})

test('读取失败时显示原因', async ($, on) => {
  mock.clock(on, { now: NOW })
  fakeFiles(on)
  on('mcp.call', () => result('no server named ccd_session_mgmt', true))

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })

  expect(await ui.find({ type: 'Text', text: /^读取会话失败：.*ccd_session_mgmt/ })).toBeDefined()
  await ui.unmount()
})

test('列表加上当前会话，并写快照给独立窗口：直接覆盖自己的文件，不改名', async ($, on) => {
  const self: Fake = { ...RUNNING, id: 'local_me', title: '会话看板独立窗口' }
  const { files } = setup(on, () => [WORKTREE], { self: () => self, stars: ['local_b'] })

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })

  expect(await ui.find({ key: 'open-local_me' })).toBeDefined()
  expect([...files.disk.keys()].sort()).toEqual(['/data/snapshots/id-s1.json', '/data/stars.json'])
  expect(files.renames).toEqual([])
  const snapshot = JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}') as BoardSnapshot
  expect(snapshot.version).toBe(2)
  expect(snapshot.writtenAt).toBe(NOW)
  expect(snapshot.rows.map(row => [row.id, row.mark, row.starred])).toEqual([
    ['local_me', 'working', false],
    ['local_b', 'idle', true],
  ])
  await ui.unmount()
})

test('没有单 ID 覆盖时用旧 stars.json 里的字符串作基线，只读一次', async ($, on) => {
  const { files } = setup(on, () => [RUNNING, WORKTREE], {
    present: { '/data/stars.json': '["local_b", 3, null]' },
  })

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  expect((await ui.find({ key: 'star-local_a' }))?.props.label).toBe('☆')
  expect((await ui.find({ key: 'star-local_b' }))?.props.label).toBe('★')

  await ui.press({ key: 'refresh' })
  expect((await ui.find({ key: 'star-local_b' }))?.props.label).toBe('★')
  const snapshot = JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}') as BoardSnapshot
  expect(snapshot.rows.map(row => [row.id, row.starred])).toEqual([
    ['local_a', false],
    ['local_b', true],
  ])
  // 看它在不在、读它的内容，各一次。
  expect(files.looks.filter(path => path === '/data/stars.json')).toHaveLength(2)
  await ui.unmount()
})

test('从没点过关注时没有 stars.json 和 stars/，第一次关注后刷新仍在', async ($, on) => {
  const { files } = setup(on, () => [RUNNING, WORKTREE])

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  expect((await ui.find({ key: 'star-local_a' }))?.props.label).toBe('☆')

  await ui.press({ key: 'star-local_a' })
  await ui.press({ key: 'refresh' })
  expect((await ui.find({ key: 'star-local_a' }))?.props.label).toBe('★')
  expect(files.disk.has('/data/stars.json')).toBe(false)
  await ui.unmount()
})

test('点星标只写单个 ID 的 desired 状态，旧列表和快照都不改', async ($, on) => {
  const { files } = setup(on, () => [RUNNING, WORKTREE], {
    present: { '/data/stars.json': '["local_b"]' },
  })

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  files.renames.length = 0

  await ui.press({ key: 'star-local_a' })
  expect(files.disk.get('/data/stars.json')).toBe('["local_b"]')
  expect(JSON.parse(files.disk.get('/data/stars/id-local_005fa.json') ?? '{}')).toEqual({ version: 1, id: 'local_a', starred: true })
  expect(files.renames).toEqual([
    [expect.stringMatching(/^\/data\/stars\/id-local_005fa\.id-s1\.\d+\.tmp$/), '/data/stars/id-local_005fa.json'],
  ])
  const snapshot = JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}') as BoardSnapshot
  expect(snapshot.rows.map(row => [row.id, row.starred])).toEqual([
    ['local_a', false],
    ['local_b', true],
  ])

  await ui.press({ key: 'star-local_b' })
  expect(JSON.parse(files.disk.get('/data/stars/id-local_005fb.json') ?? '{}')).toEqual({ version: 1, id: 'local_b', starred: false })
  expect((await ui.find({ key: 'star-local_b' }))?.props.label).toBe('☆')
  await ui.unmount()
})

const CSC_DIR = 'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319'
const CSC = `${CSC_DIR}\\csc.exe`
const CSC_32 = 'C:\\Windows\\Microsoft.NET\\Framework\\v4.0.30319\\csc.exe'
const SOURCES = [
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
]
const WINMD = 'C:\\Windows\\System32\\WinMetadata'
const EXE = /^\\data\\window\\SessionBoard-[0-9a-f]{8}\.exe$/

/**
 * 假的 Windows 主机：WINDIR 是 C:\Windows，csc 列表里的编译器在，home 是用户目录。
 * 假的 csc 成功时在 /out: 指的位置留下 exe；compile 和 launch 是 csc 与窗口程序的结果，测试里可以换。
 */
function windowsHost(
  on: On,
  {
    platform = 'windows',
    csc = [CSC],
    windir = 'C:\\Windows',
    home,
  }: { platform?: 'windows' | 'macos'; csc?: string[]; windir?: string; home?: string } = {},
) {
  const clock = mock.clock(on, { now: NOW })
  on('session.info', () => ({ value: { transcriptPath: '', platform } }))
  const env = home === undefined ? { WINDIR: windir } : { WINDIR: windir, USERPROFILE: home }
  const files = fakeFiles(on, Object.fromEntries(csc.map(path => [plain(path), ''])), undefined, env)
  const host = { compile: ran(0), launch: ran(0), runs: [] as string[][], folders: [] as (string | undefined)[], toasts: [] as string[] }
  on('process.run', (_, e) => {
    const argv = [...e.argv]
    host.runs.push(argv)
    host.folders.push(e.init?.cwd)
    if (!argv[0]?.endsWith('csc.exe')) return host.launch
    const out = argv.find(arg => arg.startsWith('/out:'))
    if (host.compile.value.exitCode === 0 && out !== undefined) {
      files.disk.set(plain(out.slice('/out:'.length)), 'MZ')
    }
    return host.compile
  })
  on('ui.toast', (_, e) => {
    host.toasts.push(e.text ?? '')
    return { value: undefined }
  })
  return { clock, files, host }
}

function openWindow($: Engine) {
  return $.command.run({
    command: 'session-board-window',
    args: '',
    origin: { kind: 'composer' },
    presentation: { isFullscreen: false, columns: 80 },
  })
}

const isCsc = (argv: string[]) => argv[0]?.endsWith('csc.exe') === true

test('第一次打开独立窗口：用 csc 编译到临时文件，改名成 exe，再启动它', async ($, on) => {
  const { files, host } = windowsHost(on)

  const done = await openWindow($)

  expect(done.text).toBe('会话看板独立窗口已打开。')
  expect(host.runs).toHaveLength(2)
  const [compile = [], launch = []] = host.runs
  expect(compile).toEqual([
    CSC,
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/utf8output',
    '/codepage:65001',
    expect.stringMatching(/^\/out:\\data\\window\\SessionBoard-[0-9a-f]{8}\.exe\.s1\.tmp\.exe$/),
    '/win32manifest:app.manifest',
    '/win32icon:app.ico',
    '/resource:stickers.png',
    '/resource:cards.png',
    '/resource:smash.png',
    '/resource:names.ttf',
    `/r:${CSC_DIR}\\WPF\\PresentationFramework.dll`,
    `/r:${CSC_DIR}\\WPF\\PresentationCore.dll`,
    `/r:${CSC_DIR}\\WPF\\WindowsBase.dll`,
    `/r:${CSC_DIR}\\System.Xaml.dll`,
    `/r:${CSC_DIR}\\System.Runtime.dll`,
    `/r:${CSC_DIR}\\System.Runtime.WindowsRuntime.dll`,
    `/r:${CSC_DIR}\\System.Numerics.Vectors.dll`,
    `/r:${WINMD}\\Windows.Foundation.winmd`,
    `/r:${WINMD}\\Windows.UI.winmd`,
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Xml.dll',
    '/r:System.Numerics.dll',
    ...SOURCES,
  ])
  // 源文件、图和字体只写了名字，所以要在 window 目录里编译
  expect(host.folders[0]).toMatch(/\\window$/)
  const exe = plain(launch[0] ?? '')
  expect(launch).toEqual([expect.stringMatching(EXE), '--launch', '--data', '\\data'])
  // csc 写的是临时文件，成功后改名成 exe；目录先由占位文件建出来
  expect(plain((compile[6] ?? '').slice('/out:'.length))).toBe(`${exe}.s1.tmp.exe`)
  expect(files.renames).toContainEqual([`${exe}.s1.tmp.exe`, exe])
  expect(files.disk.has('/data/window/.keep')).toBe(true)
  expect(host.toasts).toEqual(['正在编译会话看板独立窗口，第一次打开要等几秒…'])
})

test('再次打开时 exe 已在，不再编译，直接启动', async ($, on) => {
  const { host } = windowsHost(on)
  await openWindow($)
  host.runs.length = 0

  const again = await openWindow($)

  expect(again.text).toBe('会话看板独立窗口已打开。')
  expect(host.runs).toEqual([[expect.stringMatching(EXE), '--launch', '--data', '\\data']])
})

test('换了图标、贴纸、卡面或者字体会重新编译', async ($, on) => {
  const { files, host } = windowsHost(on)
  await openWindow($)

  for (const [i, name] of ['app.ico', 'stickers.png', 'cards.png', 'smash.png', 'names.ttf'].entries()) {
    files.disk.set(files.looks.find(path => path.endsWith(`/window/${name}`)) ?? '', `新的 ${name}`)
    await openWindow($)
    expect(host.runs.filter(isCsc)).toHaveLength(i + 2)
  }
})

test('启动新编译的窗口后删掉旧版本的 exe，其他文件不动', async ($, on) => {
  const { files } = windowsHost(on)
  files.disk.set('/data/window/SessionBoard-0badc0de.exe', 'MZ')
  files.disk.set('/data/window/window.log', 'log')

  await openWindow($)

  const left = [...files.disk.keys()].filter(path => path.startsWith('/data/window/')).sort()
  expect(left).toHaveLength(3)
  expect(left).toContain('/data/window/.keep')
  expect(left).toContain('/data/window/window.log')
  expect(left.some(path => /^\/data\/window\/SessionBoard-[0-9a-f]{8}\.exe$/.test(path))).toBe(true)
  expect(files.disk.has('/data/window/SessionBoard-0badc0de.exe')).toBe(false)
})

test('打开独立窗口后马上读一次会话列表，不等下一次看', async ($, on) => {
  const { clock, files } = windowsHost(on)
  const calls = sessionTool(on, () => [WORKTREE])
  on('command.register', (_, e) => ({ value: { command: e.name } }))
  on('session.start', (_, e) => ({ cwd: e.cwd }))
  await $.session.start({ cwd: '/', surface: 'desktop', isInteractive: true })
  await clock.advance(2_000)
  expect(calls).not.toContain('list_sessions')

  await openWindow($)
  files.controls.isWindowOpen = true
  await clock.advance(1_500)
  expect(calls).toContain('list_sessions')
})

test('先单独装过窗口、后来又装了插件：插件也用窗口那边的数据目录', async ($, on) => {
  const { files, host } = windowsHost(on, { home: 'C:\\Users\\me' })
  files.disk.set('/Users/me/.session-board/window.json', '{}')

  await openWindow($)

  const [compile = [], launch = []] = host.runs
  expect(compile[6]).toMatch(/^\/out:C:\\Users\\me\\\.session-board\\window\\SessionBoard-[0-9a-f]{8}\.exe\.s1\.tmp\.exe$/)
  expect(launch.slice(1)).toEqual(['--launch', '--data', 'C:\\Users\\me\\.session-board'])
  expect([...files.disk.keys()].filter(path => path.startsWith('/data/'))).toEqual([])
})

test('一时看不了单独装过没有：这次报错，下次再看，不会改用插件自己的目录', async ($, on) => {
  const { files, host } = windowsHost(on, { home: 'C:\\Users\\me' })
  files.disk.set('/Users/me/.session-board/window.json', '{}')
  files.busy.set('/Users/me/.session-board', 1)

  const failed = await openWindow($)
  expect(failed.text).toContain('EPERM')
  expect(host.runs).toEqual([])

  await openWindow($)
  expect(host.runs.at(-1)?.slice(1)).toEqual(['--launch', '--data', 'C:\\Users\\me\\.session-board'])
  expect([...files.disk.keys()].filter(path => path.startsWith('/data/'))).toEqual([])
})

test('没有单独装过窗口，数据还在插件自己的目录', async ($, on) => {
  const { files, host } = windowsHost(on, { home: 'C:\\Users\\me' })
  files.disk.set('/Users/me/.claude/settings.json', '{}')

  await openWindow($)

  expect(host.runs.at(-1)).toEqual([expect.stringMatching(EXE), '--launch', '--data', '\\data'])
})

test('同时点两次独立窗口只编译一次', async ($, on) => {
  const { host } = windowsHost(on)

  const [first, second] = await Promise.all([openWindow($), openWindow($)])

  expect([first.text, second.text]).toEqual(['会话看板独立窗口已打开。', '会话看板独立窗口已打开。'])
  expect(host.runs.filter(isCsc)).toHaveLength(1)
  expect(host.runs.filter(argv => !isCsc(argv))).toHaveLength(2)
})

test('编译出错时报出 error CS 那一行，不改名也不启动', async ($, on) => {
  const { files, host } = windowsHost(on)
  host.compile = ran(1, {
    stdout: [
      'C:\\mods\\session-board\\window\\Board.cs(3,9): warning CS0168: 变量已声明，但从未使用',
      'C:\\mods\\session-board\\window\\Ui.cs(12,5): error CS1002: 应输入 ;',
      '',
    ].join('\r\n'),
  })

  const done = await openWindow($)

  expect(done.text).toBe(
    '打开独立窗口失败：编译窗口程序出错：C:\\mods\\session-board\\window\\Ui.cs(12,5): error CS1002: 应输入 ;。',
  )
  expect(host.runs.filter(argv => !isCsc(argv))).toHaveLength(0)
  expect(files.renames.filter(([, to]) => to.endsWith('.exe'))).toHaveLength(0)

  // 没有 error CS 行时用输出的第一行，什么都没输出时用退出码
  host.compile = ran(3, { stderr: '\n  fatal error: 内存不足  \nmore\n' })
  expect((await openWindow($)).text).toBe('打开独立窗口失败：编译窗口程序出错：fatal error: 内存不足。')
  host.compile = ran(4)
  expect((await openWindow($)).text).toBe('打开独立窗口失败：编译窗口程序出错：退出码 4。')
})

test('窗口程序退出码不是 0 时打开失败，报 stderr 或退出码', async ($, on) => {
  const { host } = windowsHost(on)
  host.launch = ran(2, { stderr: '  无法创建窗口进程\r\n' })

  expect((await openWindow($)).text).toBe('打开独立窗口失败：无法创建窗口进程。')

  host.launch = ran(5)
  expect((await openWindow($)).text).toBe('打开独立窗口失败：退出码 5。')
})

test('找不到 csc.exe 时报错，不运行任何程序', async ($, on) => {
  const { host } = windowsHost(on, { csc: [] })

  const done = await openWindow($)

  expect(done.text).toBe(
    '打开独立窗口失败：找不到 Windows 自带的 .NET Framework 4 编译器（csc.exe）。',
  )
  expect(host.runs).toEqual([])
})

test('没有 64 位的 csc.exe 时用 32 位的，引用也从它的目录取', async ($, on) => {
  const { host } = windowsHost(on, { csc: [CSC_32] })

  expect((await openWindow($)).text).toBe('会话看板独立窗口已打开。')
  const [compile = []] = host.runs
  expect(compile[0]).toBe(CSC_32)
  expect(compile).toContain(
    '/r:C:\\Windows\\Microsoft.NET\\Framework\\v4.0.30319\\WPF\\PresentationFramework.dll',
  )
})

test('Windows 运行时元数据从找到 csc.exe 的那个 Windows 目录取', async ($, on) => {
  const csc = 'D:\\Win\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe'
  const { host } = windowsHost(on, { csc: [csc], windir: 'D:\\Win\\' })

  expect((await openWindow($)).text).toBe('会话看板独立窗口已打开。')
  const [compile = []] = host.runs
  expect(compile[0]).toBe(csc)
  expect(compile).toContain('/r:D:\\Win\\System32\\WinMetadata\\Windows.UI.winmd')
  expect(compile).toContain('/r:D:\\Win\\Microsoft.NET\\Framework64\\v4.0.30319\\System.Runtime.dll')
})

test('不是 Windows 时说明独立窗口只支持 Windows', async ($, on) => {
  const { host } = windowsHost(on, { platform: 'macos' })

  expect((await openWindow($)).text).toBe('独立窗口目前只支持 Windows。')
  expect(host.runs).toEqual([])
})

function widgetProps(bodyRows: number) {
  return {
    ...PANE,
    surface: 'desktop' as const,
    props: { ...PANE.props, placement: 'widget' as const, scroll: { offset: 0, bodyRows } },
  }
}

async function loadRows($: Engine) {
  const full = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await full.press({ key: 'refresh' })
  await full.unmount()
}

test('小组件显示紧凑列表：分组标题、会话标题和项目、多久以前，不画按钮', async ($, on) => {
  setup(on, () => [RUNNING, WORKTREE])
  await loadRows($)

  const widget = await $.ui.mount(widgetProps(20))
  expect(await widget.find({ type: 'Text', text: /^运行中（1）$/ })).toBeDefined()
  expect(await widget.find({ type: 'Text', text: /^已停下 · 24 小时内（1）$/ })).toBeDefined()
  expect(await widget.find({ type: 'Text', text: /修复示例页面/ })).toBeDefined()
  expect(await widget.find({ type: 'Text', text: /^ example-app$/ })).toBeDefined()
  expect(await widget.find({ type: 'Text', text: /^5 分钟前$/ })).toBeDefined()
  expect(await widget.findAll({ type: 'Button' })).toHaveLength(0)
  await widget.unmount()
})

test('面板拖窄后仍是紧凑行，关注和跳转按钮都在', async ($, on) => {
  setup(on, () => [RUNNING, WORKTREE])

  const ui = await $.ui.mount({
    ...PANE,
    surface: 'desktop',
    props: { ...PANE.props, bodyColumns: 28 },
  })
  await ui.press({ key: 'refresh' })

  for (const id of ['local_a', 'local_b']) {
    expect(await ui.find({ key: `star-${id}` })).toBeDefined()
    expect(await ui.find({ key: `open-${id}` })).toBeDefined()
  }
  expect(await ui.find({ type: 'Text', text: /^5 分钟前$/ })).toBeDefined()
  expect(await ui.find({ key: 'mode-starred' })).toBeDefined()
  expect(await ui.find({ key: 'window' })).toBeDefined()
  await ui.unmount()
})

test('小组件行数不够时各组轮流分行，并显示还有几个没列出', async ($, on) => {
  const many: Fake[] = Array.from({ length: 6 }, (_, i) => ({
    id: `local_s${i}`,
    title: `停下的会话 ${i}`,
    cwd: 'D:\\code\\example-tools',
    isRunning: false,
    minutesAgo: 10 + i,
    mark: 'idle',
  }))
  setup(on, () => [RUNNING, ...many])
  await loadRows($)

  // 8 行：2 行标题 + 1 行「还有」+ 5 行会话（运行中 1，已停下 4）
  const widget = await $.ui.mount(widgetProps(8))
  expect(await widget.find({ type: 'Text', text: /修复示例页面/ })).toBeDefined()
  expect(await widget.findAll({ type: 'Text', text: /^停下的会话 \d/ })).toHaveLength(4)
  expect(await widget.find({ type: 'Text', text: /^已停下 · 24 小时内（6）$/ })).toBeDefined()
  expect(await widget.find({ type: 'Text', text: /^还有 2 个$/ })).toBeDefined()
  await widget.unmount()
})

test('小组件在任何行数下都不超高，列出的加没列出的等于总数', () => {
  const group = (name: ShownGroup['group'], listed: number, total = listed): ShownGroup => ({
    group: name,
    total,
    rows: Array.from({ length: listed }, (_, i) => ({
      id: `${name}-${i}`, title: '', project: '', isRunning: false, mark: null, lastActivityAt: 0, link: null,
    })),
  })
  const boards = [
    [],
    [group('waiting', 1)],
    [group('waiting', 1), group('failed', 1), group('running', 1), group('done', 1), group('stopped', 1)],
    [group('waiting', 3), group('stopped', 12)],
    [group('running', 40, 60)],
  ]
  for (const board of boards) {
    const total = board.reduce((sum, one) => sum + one.total, 0)
    for (let bodyRows = 0; bodyRows <= 70; bodyRows++) {
      const fitted = fitWidget(board, bodyRows)
      const listed = fitted.groups.reduce((sum, one) => sum + one.rows.length, 0)
      expect(listed + fitted.hidden).toBe(total)
      expect(fitted.groups.every(one => one.rows.length > 0)).toBe(true)
      const more = fitted.hidden > 0 && bodyRows > 0 ? 1 : 0
      expect(fitted.groups.length + listed + more).toBeLessThanOrEqual(bodyRows)
      // 放得下就不能藏。
      if (board.length + total <= bodyRows && board.every(one => one.rows.length === one.total)) expect(fitted.hidden).toBe(0)
    }
  }
})

test('一组超过 40 个时，标题和“还有几个”都按实际数量算', async ($, on) => {
  setup(on, () => Array.from({ length: 60 }, (_, i) => ({ ...RUNNING, id: `local_r${i}`, title: `在跑 ${i}` })))
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  expect(await ui.find({ type: 'Text', text: /^运行中（60）$/ })).toBeDefined()
  expect(await ui.find({ type: 'Text', text: /^还有 20 个$/ })).toBeDefined()
  await ui.unmount()

  // 12 行：1 行标题 + 10 个会话 + 1 行“还有”
  const widget = await $.ui.mount(widgetProps(12))
  expect(await widget.findAll({ type: 'Text', text: /^在跑 \d/ })).toHaveLength(10)
  expect(await widget.find({ type: 'Text', text: /^运行中（60）$/ })).toBeDefined()
  expect(await widget.find({ type: 'Text', text: /^还有 50 个$/ })).toBeDefined()
  await widget.unmount()

  const tiny = await $.ui.mount(widgetProps(2))
  expect(await tiny.find({ type: 'Text', text: /^共 60 个会话$/ })).toBeDefined()
  expect(await tiny.find({ type: 'Text', text: /^运行中/ })).toBeUndefined()
  await tiny.unmount()
})

test('会话工具返回错误对象时算读取失败，保留上次的列表和成功时间', async ($, on) => {
  const clock = mock.clock(on, { now: NOW })
  const files = fakeFiles(on, {}, () => clock.now())
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  let reply = JSON.stringify([rawOf(RUNNING)])
  on('mcp.call', (_, e) => (e.tool === 'get_session' ? result('unknown session self', true) : result(reply)))

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  reply = '{"error":"boom"}'
  await clock.advance(MINUTE)
  await ui.press({ key: 'refresh' })

  expect(await ui.find({ type: 'Text', text: /^读取会话失败：会话工具返回的不是会话：.*boom/ })).toBeDefined()
  expect(await ui.find({ key: 'open-local_a' })).toBeDefined()
  const board = JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}') as BoardSnapshot
  expect(board).toMatchObject({ writtenAt: NOW, checkedAt: NOW + MINUTE })
  expect(board.rows.map(row => row.id)).toEqual(['local_a'])
  await ui.unmount()
})

test('空列表和全部归档是正常结果；认不出的单条跳过', () => {
  expect(parseSessions('[]')).toEqual([])
  expect(parseSessions(JSON.stringify([{ ...rawOf(RUNNING), isArchived: true }]))).toEqual([])
  expect(parseSessions(JSON.stringify([null, { title: '没有 id' }, rawOf(RUNNING)])).map(row => row.id)).toEqual(['local_a'])
  for (const bad of ['{}', '[null]', '[{"title":"没有 id"}]']) expect(() => parseSessions(bad)).toThrow('会话工具返回的不是会话')
})

test('只打开 claude:// 链接，其他地址当作没有链接', () => {
  const links = ['claude://claude.ai/epitaxy/a', 'CLAUDE://claude.ai/b', 'https://example.com', 'file:///C:/Windows/System32/calc.exe', '']
  const rows = parseSessions(JSON.stringify(links.map((link, i) => ({ ...rawOf(RUNNING), sessionId: `l${i}`, link }))))
  expect(rows.map(row => row.link)).toEqual([links[0], links[1], null, null, null])
})

test('会话启动后不自动打开看板，/session-board 才打开', async ($, on) => {
  const { clock, calls } = setup(on, () => [RUNNING])
  on('command.register', (_, e) => ({ value: { command: e.name } }))
  on('session.start', (_, e) => ({ cwd: e.cwd }))
  const opens: { id: string; placement?: string }[] = []
  on('ui.open', (_, e) => {
    opens.push(e)
    return { value: { isPlaced: true } }
  })

  await $.session.start({ cwd: '/', surface: 'desktop', isInteractive: true })
  await clock.advance(30_000)
  // 不打开面板；没有面板、窗口，也没有关注的会话时，没人用得上列表，不读。
  expect(opens).toEqual([])
  expect(calls.filter(tool => tool === 'list_sessions')).toEqual([])

  const done = await $.command.run({
    command: 'session-board',
    args: '',
    origin: { kind: 'composer' },
    presentation: { isFullscreen: false, columns: 80 },
  })
  expect(done.text).toBe('会话看板已打开。')
  expect(opens).toHaveLength(1)
  expect(opens[0]).toMatchObject({ id: 'session-board' })
  expect(opens[0]?.placement).toBeUndefined()
  // 打开时马上读一次。
  await clock.advance(1_000)
  expect(calls.filter(tool => tool === 'list_sessions')).toHaveLength(1)
})

test('窗口开着时，本会话状态变化后很快刷新一次，不等间隔', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [RUNNING])
  files.controls.isWindowOpen = true
  on('command.register', (_, e) => ({ value: { command: e.name } }))
  on('session.start', (_, e) => ({ cwd: e.cwd }))
  on('ui.open', () => ({ value: { isPlaced: true } }))
  on('session.state', (_, e) => ({ status: e.status }))

  await $.session.start({ cwd: '/', surface: 'desktop', isInteractive: true })
  await clock.advance(1_500)
  const listsBefore = calls.filter(tool => tool === 'list_sessions').length

  await $.session.state({ status: 'waiting', waitingFor: 'permission prompt' })
  await clock.advance(1_500)

  expect(calls.filter(tool => tool === 'list_sessions').length).toBe(listsBefore + 1)
})

test('读成功后又失败：本写者快照保留上次会话，更新检查时间和原因', async ($, on) => {
  const clock = mock.clock(on, { now: NOW })
  const files = fakeFiles(on, {}, () => clock.now())
  let failing = false
  on('mcp.call', (_, e) => {
    if (failing) return result('ccd_session_mgmt is not connected', true)
    if (e.tool === 'get_session') return result('unknown session self', true)
    return result(JSON.stringify([rawOf(WORKTREE)]))
  })
  on('command.register', (_, e) => ({ value: { command: e.name } }))
  on('session.start', (_, e) => ({ cwd: e.cwd }))
  on('ui.open', () => ({ value: { isPlaced: true } }))
  const board = () => JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}') as BoardSnapshot

  files.controls.isWindowOpen = true
  await $.session.start({ cwd: '/', surface: 'desktop', isInteractive: true })
  await clock.advance(1_500)
  expect(board()).toMatchObject({ writtenAt: NOW + 1_500, checkedAt: NOW + 1_500, error: null })

  failing = true
  // 没有会话在运行，自己读的列表满 15 秒就重读。错误只写自己的 slot；窗口再决定是否给最新成功列表显示该错误。
  await clock.advance(15_000)
  expect(board()).toMatchObject({ writtenAt: NOW + 1_500, checkedAt: NOW + 16_500, error: 'ccd_session_mgmt is not connected' })
  // 失败后也隔 15 秒再试。
  await clock.advance(10_000)
  expect(board().checkedAt).toBe(NOW + 16_500)
  await clock.advance(5_000)
  expect(board()).toMatchObject({
    writtenAt: NOW + 1_500,
    checkedAt: NOW + 31_500,
    error: 'ccd_session_mgmt is not connected',
  })
  expect(board().rows.map(row => row.id)).toEqual(['local_b'])

  failing = false
  await clock.advance(15_000)
  expect(board()).toMatchObject({ writtenAt: NOW + 46_500, checkedAt: NOW + 46_500, error: null })
})

/** 开一个桌面会话，记下弹出的提示。 */
async function startSession($: Engine, on: On) {
  const toasts: string[] = []
  on('ui.toast', (_, e) => {
    toasts.push(e.text ?? '')
    return { value: undefined }
  })
  on('command.register', (_, e) => ({ value: { command: e.name } }))
  on('session.start', (_, e) => ({ cwd: e.cwd }))
  await $.session.start({ cwd: '/', surface: 'desktop', isInteractive: true })
  return toasts
}

/** 在看板上点会话 a 的星标；它的关注文件要拒绝 refusals 次改名才放行。 */
async function starWhileBusy($: Engine, on: On, refusals: number) {
  const { clock, files } = setup(on, () => [RUNNING])
  const path = '/data/stars/id-local_005fa.json'
  files.busy.set(path, refusals)
  const toasts = await startSession($, on)
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  const pressed = ui.press({ key: 'star-local_a' })
  await clock.advance(1_000)
  await pressed
  const label = (await ui.find({ key: 'star-local_a' }))?.props.label
  await ui.unmount()
  return { files, path, toasts, label }
}

test('关注文件改名被占用拒绝时：稍等重试，照样写入，不弹提示', async ($, on) => {
  const { files, path, toasts, label } = await starWhileBusy($, on, 2)
  expect(files.renames.map(([, to]) => to)).toEqual([path, path, path])
  expect(JSON.parse(files.disk.get(path) ?? '{}')).toEqual({ version: 1, id: 'local_a', starred: true })
  expect(label).toBe('★')
  expect(toasts).toEqual([])
})

test('关注文件一直被占用：重试完删除临时文件，提示没有保存', async ($, on) => {
  const { files, toasts, label } = await starWhileBusy($, on, Infinity)
  expect(files.renames).toHaveLength(6)
  expect([...files.disk.keys()].some(path => path.endsWith('.tmp'))).toBe(false)
  expect(label).toBe('☆')
  expect(toasts).toEqual([expect.stringMatching(/^关注没有保存：.*EPERM$/)])
})

test('写不了快照时只提示一次', async ($, on) => {
  const { clock, files } = setup(on, () => [RUNNING])
  files.controls.isWindowOpen = true
  files.busy.set('/data/snapshots/id-s1.json', Infinity)

  const toasts = await startSession($, on)
  await clock.advance(20_000)
  expect(toasts).toEqual([expect.stringMatching(/^会话看板写不了给独立窗口的数据：.*EPERM$/)])
})

/** 工具结果太长时引擎给的那句说明（不是 JSON）。 */
const TOO_LONG =
  'Error: result (51,222 characters across 1,466 lines) exceeds maximum allowed tokens. Output has been saved to C:\\results\\list.txt.\nFormat: Plain text'

test('会话列表太长、引擎换成一句说明时：减半重读，之后不超过读得出的条数', async ($, on) => {
  mock.clock(on, { now: NOW })
  fakeFiles(on)
  const limits: unknown[] = []
  on('mcp.call', (_, e) => {
    if (e.tool === 'get_session') return result('unknown session self', true)
    const limit = Number(e.args?.limit)
    limits.push(limit)
    return limit > 20 ? result(TOO_LONG) : result(JSON.stringify([rawOf(RUNNING)]))
  })

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  expect(await ui.find({ key: 'open-local_a' })).toBeDefined()
  expect(await ui.find({ type: 'Text', text: /^读取会话失败/ })).toBeUndefined()
  expect(limits).toEqual([40, 20])

  // 按长度算出来的条数更多，也不超过换成说明时减半得到的上限。
  await ui.press({ key: 'refresh' })
  expect(limits).toEqual([40, 20, 20])
  await ui.unmount()
})

test('减到最少还是太长：报出那句说明，不报 JSON 解析错误', async ($, on) => {
  mock.clock(on, { now: NOW })
  fakeFiles(on)
  on('mcp.call', () => result(TOO_LONG))

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })

  expect(await ui.find({ type: 'Text', text: /^读取会话失败：Error: result .* exceeds maximum allowed tokens/ })).toBeDefined()
  expect(await ui.find({ type: 'Text', text: /JSON/ })).toBeUndefined()
  await ui.unmount()
})

test('桌面会话一开始就读不到会话列表：不停止轮询，并把原因写给独立窗口', async ($, on) => {
  const clock = mock.clock(on, { now: NOW })
  const files = fakeFiles(on, {}, () => clock.now())
  files.controls.isWindowOpen = true
  let lists = 0
  on('mcp.call', (_, e) => {
    if (e.tool === 'list_sessions') lists++
    return result('ccd_session_mgmt is not connected', true)
  })
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  on('command.register', (_, e) => ({ value: { command: e.name } }))
  on('session.start', (_, e) => ({ cwd: e.cwd }))
  on('ui.open', () => ({ value: { isPlaced: true } }))

  await $.session.start({ cwd: '/', surface: 'desktop', isInteractive: true })
  await clock.advance(61_500)

  // 第 1.5 秒读一次，之后每 15 秒一次，超过放弃的 3 次也接着读
  expect(lists).toBe(5)
  const board = JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}') as BoardSnapshot
  expect(board.error).toBe('ccd_session_mgmt is not connected')
})

test('终端会话没有会话工具：读 3 次就不再轮询', async ($, on) => {
  const clock = mock.clock(on, { now: NOW })
  const files = fakeFiles(on, {}, () => clock.now())
  files.controls.isWindowOpen = true
  let calls = 0
  on('mcp.call', () => {
    calls++
    return result('no server named ccd_session_mgmt', true)
  })
  on('session.surfaces', () => ({ value: ['terminal'] as const }))
  on('command.register', (_, e) => ({ value: { command: e.name } }))
  on('session.start', (_, e) => ({ cwd: e.cwd }))

  await $.session.start({ cwd: '/', surface: 'terminal', isInteractive: true })
  await clock.advance(60_000)
  expect(calls).toBe(3)
  await clock.advance(120_000)
  expect(calls).toBe(3)
})

// ───────────────────────── 实时动态和停止 ─────────────────────────

const SELF: Fake = { ...RUNNING, id: 'local:me', title: '本会话' }
/** fileKey('local:me')：冒号换成下划线。 */
const PEER_FILE = '/data/peers/local_me.json'
const stopFile = (turnId: string) => `/data/requests-v2/id-local_003ame/id-${turnId}.stop`
const STOP_FILE = stopFile('t1')
/** 一轮开始后，先等 0.4 秒写 peers 文件，再隔 1 秒看第一次停止请求。 */
const STOP_SEEN_MS = 1_400

/** 读到本会话 id（刷新一次），并把一轮的各个事件接到假的引擎上。 */
async function liveSession($: Engine, on: On) {
  const ctx = setup(on, () => [WORKTREE], { self: () => SELF })
  ctx.files.controls.isWindowOpen = true
  on('turn.start', (_, e) => ({ turnId: e.turnId }))
  on('turn.complete', (_, e) => ({ text: e.answer }))
  const tool: { run: () => ToolCallResult } = { run: () => ({ result: {}, text: '' }) }
  on('tool.call', () => tool.run())
  const said = { answer: '' }
  on('turn.step', async function* (_, e) {
    return { turnId: e.turnId, index: e.index, answer: said.answer, toolUses: [], stopReason: 'end_turn' as const, usage: null }
  })
  const aborts: string[] = []
  on('turn.abort', (_, e) => {
    aborts.push(e.turnId)
    return { value: undefined }
  })
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  await ui.unmount()
  const peer = () => JSON.parse(ctx.files.disk.get(PEER_FILE) ?? 'null') as PeerSnapshot | null
  /** 模型这一步说了 answer。 */
  const step = async (turnId: string, answer: string) => {
    said.answer = answer
    const stream = $.turn.step({ turnId, index: 0, model: 'opus', messageCount: 1 })
    for await (const _ of stream) {
      // 流要读完，钩子才走到 next 之后
    }
    return stream.result
  }
  return { ...ctx, aborts, peer, step, tool }
}

function complete($: Engine, turnId: string, answer: string) {
  return $.turn.complete({ turnId, answer, durationMs: 1_000, isAborted: false, reason: 'answer' })
}

test('独立窗口开着时写本会话的 peers 文件并每 15 秒续一次，直接覆盖，不改名', async ($, on) => {
  const { clock, files } = setup(on, () => [WORKTREE], { self: () => SELF })
  files.controls.isWindowOpen = true
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  const peer = () => JSON.parse(files.disk.get(PEER_FILE) ?? 'null') as PeerSnapshot | null
  await startSession($, on)
  await clock.advance(1_500)

  expect(peer()).toEqual({ version: 2, id: 'local:me', at: NOW + 1_500, running: false, turnId: null, activity: '', answer: '' })
  await clock.advance(14_500)
  expect(peer()?.at).toBe(NOW + 1_500)
  await clock.advance(500)
  expect(peer()?.at).toBe(NOW + 16_500)
  await clock.advance(15_000)
  expect(peer()?.at).toBe(NOW + 31_500)
  expect(files.renames).toEqual([])
})

test('列表每 5 秒读一次时，peers 文件也只隔 20 秒左右续一次', async ($, on) => {
  // RUNNING 没有 peers 文件，它的变化只能从列表里看出来。
  const { clock, calls, files } = setup(on, () => [RUNNING], { self: () => SELF })
  files.controls.isWindowOpen = true
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  await startSession($, on)
  await clock.advance(61_500)

  expect(calls.filter(tool => tool === 'list_sessions')).toHaveLength(13)
  expect(files.looks.filter(path => path === PEER_FILE)).toHaveLength(4)
})

test('独立窗口没开时不写 peers 文件，动态变了也不写', async ($, on) => {
  const { clock, files } = setup(on, () => [WORKTREE], { self: () => SELF })
  on('turn.start', (_, e) => ({ turnId: e.turnId }))
  await startSession($, on)
  await clock.advance(1_500)
  await $.turn.start({ text: '查一下', turnId: 't1' })
  await clock.advance(30_000)
  expect(files.looks).not.toContain(PEER_FILE)
})

test('peers 文件排着队写：上一次还没写完时，新的动态等它写完再写', async ($, on) => {
  const { clock, files, peer } = await liveSession($, on)
  const started: PeerSnapshot[] = []
  let finish: (() => void) | undefined
  files.controls.beforeWrite = (path, text) => {
    if (path !== PEER_FILE) return
    started.push(JSON.parse(text) as PeerSnapshot)
    return new Promise(resolve => { finish = resolve })
  }

  await $.turn.start({ text: '', turnId: 't1' })
  await clock.advance(400)
  await complete($, 't1', '完成')
  await clock.advance(400)
  expect(started.map(one => one.running)).toEqual([true])

  finish?.()
  await clock.advance(1)
  expect(started.map(one => one.running)).toEqual([true, false])
  finish?.()
  await clock.advance(1)
  expect(peer()).toMatchObject({ running: false, answer: '完成' })
})

test('一轮里写“正在思考”、工具动态和模型说的话，结束时记下回复的第一行', async ($, on) => {
  const { clock, peer, step } = await liveSession($, on)

  await $.turn.start({ text: '查一下插件文档', turnId: 't1' })
  await clock.advance(400)
  expect(peer()).toMatchObject({ running: true, activity: '正在思考' })

  await $.tool.call({ tool: 'WebSearch', query: '如何安装插件\n并打开面板', mode: 'standard' })
  await clock.advance(400)
  expect(peer()?.activity).toBe('已搜索“如何安装插件”')

  await $.tool.call({ tool: 'Read', file_path: 'D:\\code\\example-app\\README.md' })
  await clock.advance(400)
  expect(peer()?.activity).toBe('已读 README.md')

  // 记账类工具和子代理里的调用不改动态
  await $.tool.call({ tool: 'TodoWrite', todos: [] })
  await $.tool.call({ tool: 'Bash', command: 'ls', description: '列文件', agentId: 'a1' })
  await clock.advance(400)
  expect(peer()?.activity).toBe('已读 README.md')

  await step('t1', '\n## 我先读取相关 **Skill** 和项目文档\n然后再改')
  await clock.advance(400)
  expect(peer()?.activity).toBe('我先读取相关 Skill 和项目文档')

  await complete($, 't1', '改好了，`npm test` 全部通过。\n细节如下')
  await clock.advance(400)
  expect(peer()).toMatchObject({ running: false, activity: '', answer: '改好了，npm test 全部通过。' })
})

test('停下来等人时写它在问什么、等什么', async ($, on) => {
  const { clock, peer, tool } = await liveSession($, on)
  await $.turn.start({ text: '改回调', turnId: 't1' })
  // 等人的时候工具还没返回：动态停在调用前写的那一句。
  const asking = async (call: { tool: string } & Record<string, unknown>) => {
    let answer: (result: ToolCallResult) => void = () => undefined
    tool.run = (() => new Promise<ToolCallResult>(resolve => { answer = resolve })) as unknown as () => ToolCallResult
    const done = $.tool.call(call as Parameters<typeof $.tool.call>[0])
    await clock.advance(400)
    const shown = peer()?.activity
    answer({ result: {}, text: '' })
    await done
    await clock.advance(400)
    return [shown, peer()?.activity]
  }

  const question = { question: '要保留旧的回调签名兼容吗？\n保留的话两套验签同时跑', header: '兼容', options: [], multiSelect: false }
  expect(await asking({ tool: 'AskUserQuestion', questions: [question] })).toEqual(['要保留旧的回调签名兼容吗？', '你已经回答了'])
  expect(await asking({ tool: 'AskUserQuestion', questions: [] })).toEqual(['有问题要问你', '你已经回答了'])
  expect(await asking({ tool: 'ExitPlanMode', plan: '先改表' })).toEqual(['计划写好了，等你确认', '计划已确认'])
})

test('这一轮没说话就结束时，不留着上一轮的回复', async ($, on) => {
  const { clock, peer } = await liveSession($, on)
  await $.turn.start({ text: '改回调', turnId: 't1' })
  await complete($, 't1', '改好了')
  await clock.advance(400)
  expect(peer()?.answer).toBe('改好了')

  await $.turn.start({ text: '再跑一遍测试', turnId: 't2' })
  await clock.advance(400)
  expect(peer()).toMatchObject({ running: true, answer: '' })
  await complete($, 't2', '')
  await clock.advance(400)
  expect(peer()).toMatchObject({ running: false, answer: '' })
})

test('工具被拒绝、报错或抛异常时不说“已完成”，写明失败', async ($, on) => {
  const { clock, peer, tool } = await liveSession($, on)
  await $.turn.start({ text: '改文件', turnId: 't1' })
  const after = async (run: () => ToolCallResult) => {
    tool.run = run
    await $.tool.call({ tool: 'Read', file_path: 'D:\\code\\example-app\\README.md' }).catch(() => undefined)
    await clock.advance(400)
    return peer()?.activity
  }

  expect(await after(() => ({ deny: '不允许读' }))).toBe('被拒绝 · 读 README.md')
  expect(await after(() => ({ result: {}, text: '已读' }))).toBe('已读 README.md')
  expect(await after(() => ({ result: '文件不存在', text: '文件不存在', isError: true }))).toBe('失败 · 读 README.md')
  expect(await after(() => ({ result: {}, text: '' }))).toBe('已读 README.md')
  expect(await after(() => { throw new Error('工具崩了') })).toBe('失败 · 读 README.md')
})

test('子代理的一轮不算本会话的一轮', async ($, on) => {
  const { clock, peer } = await liveSession($, on)

  await $.turn.start({ text: '', turnId: 'sub', agentId: 'a1' })
  await clock.advance(400)
  // 子代理的一轮不改动态，也就不写 peers 文件。
  expect(peer()).toBeNull()
})

test('窗口写的停止请求由本会话取走，停下正在跑的这一轮', async ($, on) => {
  const { clock, files, aborts } = await liveSession($, on)

  await $.turn.start({ text: '跑测试', turnId: 't1' })
  files.disk.set(STOP_FILE, JSON.stringify({ version: 2, turnId: 't1', at: NOW }))
  await clock.advance(STOP_SEEN_MS)

  expect(aborts).toEqual(['t1'])
  expect(files.disk.has(STOP_FILE)).toBe(false)
})

test('独立窗口关着时不看停止请求，开了以后才看，再关上又不看', async ($, on) => {
  const { clock, files } = setup(on, () => [WORKTREE], { self: () => SELF })
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  on('turn.start', (_, e) => ({ turnId: e.turnId }))
  await startSession($, on)
  await clock.advance(1_500)
  /** 接下来 ms 毫秒里看了几次停止请求。 */
  const looksIn = async (ms: number) => {
    files.looks.length = 0
    await clock.advance(ms)
    return files.looks.filter(path => path === STOP_FILE).length
  }

  await $.turn.start({ text: '跑测试', turnId: 't1' })
  expect(await looksIn(MINUTE)).toBe(0)

  // 最多 15 秒发现窗口开了，之后每秒看一次。
  files.controls.isWindowOpen = true
  await clock.advance(15_000)
  expect(await looksIn(10_000)).toBe(10)

  // 上次看到的 window.alive 过 30 秒才算关了。
  files.controls.isWindowOpen = false
  await clock.advance(MINUTE)
  expect(await looksIn(MINUTE)).toBe(0)
})

test('过期或读不懂的停止请求只删掉，不停任何一轮', async ($, on) => {
  const { clock, files, aborts } = await liveSession($, on)

  await $.turn.start({ text: '跑测试', turnId: 't1' })
  files.disk.set(STOP_FILE, JSON.stringify({ version: 2, turnId: 't1', at: NOW - 60_000 }))
  await clock.advance(STOP_SEEN_MS)
  expect(files.disk.has(STOP_FILE)).toBe(false)

  files.disk.set(STOP_FILE, '{')
  await clock.advance(1_000)
  expect(files.disk.has(STOP_FILE)).toBe(false)
  expect(aborts).toEqual([])
})

test('这一轮结束后不再看停止请求', async ($, on) => {
  const { clock, files, aborts } = await liveSession($, on)

  await $.turn.start({ text: '跑测试', turnId: 't1' })
  await clock.advance(STOP_SEEN_MS)
  await complete($, 't1', '好了')
  files.disk.set(STOP_FILE, JSON.stringify({ version: 2, turnId: 't1', at: clock.now() }))
  await clock.advance(5_000)

  expect(aborts).toEqual([])
  expect(files.disk.has(STOP_FILE)).toBe(true)
})

test('上一轮的停止请求不能中止下一轮，旧版和未来时间请求也不能执行', async ($, on) => {
  const { clock, files, aborts } = await liveSession($, on)
  await $.turn.start({ text: '第一轮', turnId: 't1' })
  files.disk.set(STOP_FILE, JSON.stringify({ version: 2, turnId: 't1', at: NOW }))
  await complete($, 't1', '好了')
  await $.turn.start({ text: '下一轮', turnId: 't2' })
  await clock.advance(STOP_SEEN_MS)
  files.disk.set(stopFile('t2'), JSON.stringify({ at: NOW }))
  await clock.advance(1_000)
  expect(files.disk.has(stopFile('t2'))).toBe(false)
  files.disk.set(stopFile('t2'), JSON.stringify({ version: 2, turnId: 't2', at: NOW + 60_000 }))
  await clock.advance(1_000)
  expect(files.disk.has(stopFile('t2'))).toBe(false)
  expect(aborts).toEqual([])
})

test('关注只改关注列表，不重写已有快照或把旧数据刷新成现在', async ($, on) => {
  const { clock, files } = setup(on, () => [RUNNING])
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  const before = files.disk.get('/data/snapshots/id-s1.json')
  await clock.advance(120_000)
  await ui.press({ key: 'star-local_a' })
  expect(files.disk.get('/data/snapshots/id-s1.json')).toBe(before)
  await ui.unmount()
})

test('停止协议与 C# 共用编码夹具', async ($, on) => {
  const fixture = IPC_CONTRACT
  const { clock, files } = setup(on, () => [], { self: () => ({ ...SELF, id: fixture.sessionId }) })
  files.controls.isWindowOpen = true
  on('turn.start', (_, e) => ({ turnId: e.turnId }))
  on('turn.complete', (_, e) => ({ text: e.answer }))
  const aborts: string[] = []
  const warnings: string[] = []
  on('ui.toast', (_, e) => { warnings.push(e.text); return { value: undefined } })
  on('turn.abort', (_, e) => { aborts.push(e.turnId); return { value: undefined } })
  await loadRows($)
  await $.turn.start({ text: '', turnId: fixture.turnId })
  const oldPath = `/data/${fixture.requestPath}`
  files.disk.set(oldPath, JSON.stringify({ version: 2, turnId: fixture.turnId, at: NOW }))
  await clock.advance(STOP_SEEN_MS)
  expect(aborts).toEqual([fixture.turnId])
  expect(warnings).toEqual([])
  expect(files.removals).toEqual([oldPath])
  expect(files.disk.has(oldPath)).toBe(false)
})

test('手动刷新与后台刷新共用队列，旧响应不会抢在新结果之后写入', async ($, on) => {
  const clock = mock.clock(on, { now: NOW })
  const files = fakeFiles(on, {}, () => clock.now())
  const snapshots: BoardSnapshot[] = []
  files.controls.beforeWrite = (path, text) => {
    if (path === '/data/snapshots/id-s1.json') snapshots.push(JSON.parse(text) as BoardSnapshot)
  }
  let release: (() => void) | undefined
  const held = new Promise<void>(resolve => { release = resolve })
  let entered: (() => void) | undefined
  const started = new Promise<void>(resolve => { entered = resolve })
  let count = 0
  on('mcp.call', async (_, e) => {
    if (e.tool === 'get_session') return result('unknown self', true)
    count++
    if (count === 1) { entered?.(); await held }
    return result(JSON.stringify([rawOf({ ...RUNNING, title: count === 1 ? '旧请求' : '新请求' })]))
  })
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  const first = ui.press({ key: 'refresh' })
  await started
  const second = ui.press({ key: 'refresh' })
  await clock.advance(3_000)
  expect(count).toBe(1)
  release?.()
  await Promise.all([first, second])
  expect(count).toBe(2)
  const snapshot = JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}') as BoardSnapshot
  expect(snapshot.rows[0]?.title).toBe('新请求')
  expect(snapshot.writtenAt).toBe(NOW + 3_000)
  expect(snapshot.requestedAt).toBe(NOW + 3_000)
  expect(snapshots[0]?.requestedAt).toBe(NOW)
  expect(snapshots[0]?.writtenAt).toBe(NOW + 3_000)
  await ui.unmount()
})

test('其他写者在本次关注读写之间修改另一 ID，两个操作都保留', async ($, on) => {
  const { files } = setup(on, () => [RUNNING, WORKTREE], { present: { '/data/stars.json': '[]' } })
  let injected = false
  files.controls.beforeRename = (_, to) => {
    if (!injected && to === '/data/stars/id-local_005fa.json') {
      injected = true
      files.disk.set('/data/stars/id-local_005fb.json', JSON.stringify({ version: 1, id: 'local_b', starred: true }))
    }
  }
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  await ui.press({ key: 'star-local_a' })
  await ui.press({ key: 'refresh' })
  expect((await ui.find({ key: 'star-local_a' }))?.props.label).toBe('★')
  expect((await ui.find({ key: 'star-local_b' }))?.props.label).toBe('★')
  expect(files.disk.get('/data/stars.json')).toBe('[]')
  await ui.unmount()
})

test('旧 stars.json 不能恢复已取消的关注', async ($, on) => {
  setup(on, () => [RUNNING], {
    present: {
      '/data/stars.json': '["local_a"]',
      '/data/stars/id-local_005fa.json': JSON.stringify({ version: 1, id: 'local_a', starred: false }),
    },
  })
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  expect((await ui.find({ key: 'star-local_a' }))?.props.label).toBe('☆')
  await ui.unmount()
})

test('读不到会话时只写自己的失败 slot，不碰其他写者的新快照', async ($, on) => {
  const clock = mock.clock(on, { now: NOW })
  const newest = JSON.stringify({ version: 2, requestedAt: NOW, writtenAt: NOW, checkedAt: NOW, error: null, rows: [] })
  const files = fakeFiles(on, { '/data/snapshots/id-other.json': newest, '/data/board.json': 'legacy' }, () => clock.now())
  on('mcp.call', () => result('暂时失败', true))
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await clock.advance(30_000)
  await ui.press({ key: 'refresh' })
  expect(files.disk.get('/data/snapshots/id-other.json')).toBe(newest)
  expect(files.disk.get('/data/board.json')).toBe('legacy')
  expect(JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}').error).toBe('暂时失败')
  await ui.unmount()
})

test('读取旧停止请求期间切到下一轮，新轮请求不会被旧消费者删除', async ($, on) => {
  const { clock, files } = setup(on, () => [], { self: () => SELF })
  files.controls.isWindowOpen = true
  on('turn.start', (_, e) => ({ turnId: e.turnId }))
  on('turn.complete', (_, e) => ({ text: e.answer }))
  const aborts: string[] = []
  on('turn.abort', (_, e) => { aborts.push(e.turnId); return { value: undefined } })
  let switched = false
  files.controls.beforeRead = async path => {
    if (path !== STOP_FILE || switched) return
    switched = true
    await complete($, 't1', '完成')
    await $.turn.start({ text: '', turnId: 't2' })
    files.disk.set(stopFile('t2'), JSON.stringify({ version: 2, turnId: 't2', at: NOW }))
  }
  await loadRows($)
  await $.turn.start({ text: '', turnId: 't1' })
  files.disk.set(STOP_FILE, JSON.stringify({ version: 2, turnId: 't1', at: NOW }))
  await clock.advance(STOP_SEEN_MS)
  expect(aborts).toEqual([])
  expect(files.disk.has(STOP_FILE)).toBe(false)
  expect(files.disk.has(stopFile('t2'))).toBe(true)
  await clock.advance(STOP_SEEN_MS)
  expect(aborts).toEqual(['t2'])
  expect(files.disk.has(stopFile('t2'))).toBe(false)
})

test('快照和临时文件按无碰撞的写者 ID 起名，每次写的临时文件都不同名', async ($, on) => {
  const { files } = setup(on, () => [RUNNING])
  files.controls.sessionId = 's:1'
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  await ui.press({ key: 'refresh' })
  expect(files.disk.has('/data/snapshots/id-s_003a1.json')).toBe(true)

  await ui.press({ key: 'star-local_a' })
  await ui.press({ key: 'star-local_a' })
  const temporary = files.renames.map(([from]) => from)
  expect(temporary).toHaveLength(2)
  for (const name of temporary) expect(name).toMatch(/^\/data\/stars\/id-local_005fa\.id-s_003a1\.\d+\.tmp$/)
  expect(new Set(temporary).size).toBe(2)
  await ui.unmount()
})

test('重载后第一次请求失败，也保留该会话磁盘里的最后成功快照', async ($, on) => {
  mock.clock(on, { now: NOW })
  const kept = { id: 'kept', title: '留下的', project: 'p', isRunning: false, mark: 'idle', lastActivityAt: NOW - 3000, link: null, starred: false }
  const saved = { version: 2, requestedAt: NOW - 2000, writtenAt: NOW - 1000, checkedAt: NOW - 1000, error: null, rows: [kept] }
  const files = fakeFiles(on, { '/data/snapshots/id-s1.json': JSON.stringify(saved) })
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  on('mcp.call', () => result('暂时失败', true))
  await loadRows($)
  expect(JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}')).toEqual({ ...saved, checkedAt: NOW, error: '暂时失败' })
})

const DAY = 24 * 60 * MINUTE

test('写成自己的快照后，每 10 分钟清一次：10 分钟没更新的快照、一天没动的 peers 文件和残留临时文件', async ($, on) => {
  const { clock, files } = setup(on, () => [RUNNING], {
    present: {
      '/data/board.json': 'legacy',
      '/data/snapshots/id-dead.json': 'dead',
      '/data/snapshots/id-dead.id-dead.7.tmp': 'half',
      '/data/snapshots/id-recent.json': 'recent',
      '/data/peers/local_dead.json': 'dead',
      '/data/peers/local_recent.json': 'recent',
    },
  })
  files.mtimes.set('/data/board.json', NOW - 2 * DAY)
  files.mtimes.set('/data/snapshots/id-dead.json', NOW - 10 * MINUTE - 1)
  files.mtimes.set('/data/snapshots/id-dead.id-dead.7.tmp', NOW - 2 * DAY)
  files.mtimes.set('/data/snapshots/id-recent.json', NOW - 10 * MINUTE)
  files.mtimes.set('/data/peers/local_dead.json', NOW - DAY - 1)
  files.mtimes.set('/data/peers/local_recent.json', NOW - DAY)

  await loadRows($)
  expect([...files.removals].sort()).toEqual([
    '/data/peers/local_dead.json',
    '/data/snapshots/id-dead.id-dead.7.tmp',
    '/data/snapshots/id-dead.json',
  ])
  expect([...files.disk.keys()].sort()).toEqual([
    '/data/board.json',
    '/data/peers/local_recent.json',
    '/data/snapshots/id-recent.json',
    '/data/snapshots/id-s1.json',
  ])

  files.removals.length = 0
  await clock.advance(10 * MINUTE - 1)
  await loadRows($)
  expect(files.removals).toEqual([])
  await clock.advance(1)
  await loadRows($)
  expect([...files.removals].sort()).toEqual(['/data/peers/local_recent.json', '/data/snapshots/id-recent.json'])
  expect([...files.disk.keys()].sort()).toEqual(['/data/board.json', '/data/snapshots/id-s1.json'])
})

test('读不到会话列表时不清理：旧快照可能是窗口唯一能用的数据', async ($, on) => {
  mock.clock(on, { now: NOW })
  const files = fakeFiles(on, { '/data/snapshots/id-dead.json': 'dead' })
  files.mtimes.set('/data/snapshots/id-dead.json', NOW - 2 * DAY)
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  on('mcp.call', () => result('暂时失败', true))

  await loadRows($)
  expect(files.disk.get('/data/snapshots/id-dead.json')).toBe('dead')
  expect(files.removals).toEqual([])
})

// ───────────────────────── 少调会话工具 ─────────────────────────

/** 别的会话（写者 id-other）在 requestedAt 读到 rows，写成快照。 */
function putSnapshot(files: ReturnType<typeof fakeFiles>, requestedAt: number, rows: Fake[], listLimit?: number) {
  const path = '/data/snapshots/id-other.json'
  const parsed = parseSessions(JSON.stringify(rows.map(rawOf)))
  files.disk.set(path, JSON.stringify({
    version: 2,
    requestedAt,
    writtenAt: requestedAt + 100,
    checkedAt: requestedAt + 100,
    error: null,
    rows: parsed.map(row => ({ ...row, starred: false })),
    listLimit,
  }))
  files.mtimes.set(path, requestedAt + 100)
}

/** 本会话的看板面板正摆着。 */
function placePane(on: On) {
  on('ui.panes', () => ({ value: [{ id: PANE.requestId, title: '会话看板', isShown: true, isFocused: false, isPlaced: true }] }))
}

test('别的会话刚读过列表：直接用它的快照，不调会话工具，也不写自己的快照', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [RUNNING])
  placePane(on)
  putSnapshot(files, NOW, [WORKTREE])
  await startSession($, on)
  await clock.advance(1_500)

  expect(calls.filter(tool => tool === 'list_sessions')).toEqual([])
  expect(files.disk.has('/data/snapshots/id-s1.json')).toBe(false)
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  expect(await ui.find({ key: 'open-local_b' })).toBeDefined()

  // 它又读了一次：跟着换成新的。
  putSnapshot(files, NOW + 4_000, [{ ...WORKTREE, title: '换了标题' }])
  await clock.advance(5_000)
  expect(await ui.find({ type: 'Text', text: /换了标题/ })).toBeDefined()
  expect(calls.filter(tool => tool === 'list_sessions')).toEqual([])
  await ui.unmount()
})

test('别的会话的快照正好写到一半时先用上次读到的，不抢着读；写完再换', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [RUNNING])
  placePane(on)
  putSnapshot(files, NOW, [WORKTREE])
  await startSession($, on)
  await clock.advance(1_500)
  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })

  for (const half of ['', '{"version":2,"requestedAt":']) {
    files.disk.set('/data/snapshots/id-other.json', half)
    files.mtimes.set('/data/snapshots/id-other.json', clock.now())
    await clock.advance(5_000)
    expect(await ui.find({ key: 'open-local_b' })).toBeDefined()
  }
  putSnapshot(files, NOW + 11_000, [{ ...WORKTREE, title: '换了标题' }])
  await clock.advance(5_000)
  expect(await ui.find({ type: 'Text', text: /换了标题/ })).toBeDefined()
  expect(calls).toEqual([])
  await ui.unmount()
})

test('别的会话的列表停更后，多等 8 秒由本会话接手；之后自己的列表满 15 秒就重读', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [WORKTREE])
  files.controls.isWindowOpen = true
  putSnapshot(files, NOW, [WORKTREE])
  await startSession($, on)
  const lists = () => calls.filter(tool => tool === 'list_sessions').length

  // 没有会话在运行：满 15 + 8 = 23 秒才接手，本会话在第 1.5、16.5、31.5 秒看。
  await clock.advance(31_000)
  expect(lists()).toBe(0)
  await clock.advance(500)
  expect(lists()).toBe(1)
  await clock.advance(14_500)
  expect(lists()).toBe(1)
  await clock.advance(500)
  expect(lists()).toBe(2)
})

test('没人在看时：有关注的会话 2 分钟读一次，没有关注的会话就不读', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [RUNNING], { stars: ['local_a'] })
  await startSession($, on)
  const lists = () => calls.filter(tool => tool === 'list_sessions').length

  await clock.advance(1_500)
  expect(lists()).toBe(1)
  await clock.advance(2 * MINUTE - 500)
  expect(lists()).toBe(1)
  await clock.advance(500)
  expect(lists()).toBe(2)

  files.disk.set('/data/stars/id-local_005fa.json', JSON.stringify({ version: 1, id: 'local_a', starred: false }))
  await clock.advance(10 * MINUTE)
  expect(lists()).toBe(2)
})

test('只关注了别的工具的会话时，没人在看就不读 Claude 的会话列表', async ($, on) => {
  const { clock, calls } = setup(on, () => [RUNNING], { stars: ['codex:01a2'] })
  await startSession($, on)
  await clock.advance(10 * MINUTE)
  expect(calls).toEqual([])
})

/** get_usage 的结果：status 是 ok 时带各档额度。 */
function usageOf(status: string, percentUsed = 16) {
  return {
    plan: {
      status,
      plan: 'Max',
      windows: [
        { label: '5-hour limit', percentUsed, resetsAt: '2026-11-20T12:40:00Z', resetsIn: '2 hr 40 min' },
        { label: 'Weekly · all models', percentUsed: 62 },
        { label: '没有用量的' },
      ],
    },
    context: { percentUsed: 30 },
  }
}

test('独立窗口开着时 2 分钟读一次剩余额度，写进 quota.json；关上就不读', async ($, on) => {
  let percentUsed = 16
  const { clock, calls, files } = setup(on, () => [RUNNING], { usage: () => usageOf('ok', percentUsed) })
  files.controls.isWindowOpen = true
  await startSession($, on)
  const reads = () => calls.filter(tool => tool === 'get_usage').length
  const saved = () => JSON.parse(files.disk.get('/data/quota.json') ?? 'null')

  await clock.advance(1_500)
  expect(saved()).toEqual({
    version: 1,
    at: NOW + 1_500,
    windows: [
      { label: '5-hour limit', percentUsed: 16, resetsAt: '2026-11-20T12:40:00Z' },
      { label: 'Weekly · all models', percentUsed: 62, resetsAt: null },
    ],
  })
  percentUsed = 17
  await clock.advance(2 * MINUTE - 1_500)
  expect(reads()).toBe(1)
  await clock.advance(5_000)
  expect(reads()).toBe(2)
  expect(saved().windows[0].percentUsed).toBe(17)

  files.controls.isWindowOpen = false
  await clock.advance(10 * MINUTE)
  expect(reads()).toBe(2)
})

test('读额度一直没回应时，列表照常读，peers 文件照常续', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [WORKTREE], { self: () => SELF, usage: () => new Promise(() => undefined) })
  files.controls.isWindowOpen = true
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  await startSession($, on)
  await clock.advance(46_500)

  expect(calls.filter(tool => tool === 'get_usage')).toHaveLength(1)
  const snapshot = JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}') as BoardSnapshot
  expect(snapshot.requestedAt).toBe(NOW + 46_500)
  expect((JSON.parse(files.disk.get(PEER_FILE) ?? '{}') as PeerSnapshot).at).toBe(NOW + 46_500)
})

test('get_usage 的结果不是 JSON 时当作没读到，不弹提示', async ($, on) => {
  const { clock, files } = setup(on, () => [WORKTREE], { usage: () => '结果太长，已存到文件' })
  files.controls.isWindowOpen = true
  const toasts = await startSession($, on)
  await clock.advance(MINUTE)
  expect(toasts).toEqual([])
  expect(files.disk.has('/data/quota.json')).toBe(false)
})

test('别的会话刚写过 quota.json 时不再读', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [RUNNING], { usage: () => usageOf('ok'), present: { '/data/quota.json': '{}' } })
  files.controls.isWindowOpen = true
  await startSession($, on)
  await clock.advance(MINUTE)
  expect(calls).toContain('list_sessions')
  expect(calls).not.toContain('get_usage')
})

test('没拿到额度时留着上次的；按量付费没有额度时写成空的', async ($, on) => {
  let usage: unknown = usageOf('ok')
  const { clock, files } = setup(on, () => [RUNNING], { usage: () => usage })
  files.controls.isWindowOpen = true
  await startSession($, on)
  await clock.advance(1_500)
  const first = files.disk.get('/data/quota.json')

  usage = { plan: { status: 'unavailable' } }
  await clock.advance(3 * MINUTE)
  expect(files.disk.get('/data/quota.json')).toBe(first)

  usage = { plan: { status: 'not_applicable' } }
  await clock.advance(3 * MINUTE)
  expect(JSON.parse(files.disk.get('/data/quota.json') ?? 'null').windows).toEqual([])
})

test('每次读的条数按上次每条的长度算，结果不超过 4 万字符', async ($, on) => {
  mock.clock(on, { now: NOW })
  fakeFiles(on)
  const limits: number[] = []
  const sizes: number[] = []
  on('mcp.call', (_, e) => {
    if (e.tool === 'get_session') return result('unknown session self', true)
    const limit = Number(e.args?.limit)
    limits.push(limit)
    // 和会话工具一样缩进两格；每条约 900 字符。
    const items = Array.from({ length: limit }, (_, i) => ({ ...rawOf({ ...WORKTREE, id: `local_${i}` }), label: 'x'.repeat(600) }))
    const text = JSON.stringify(items, null, 2)
    sizes.push(text.length)
    return result(text)
  })

  const ui = await $.ui.mount({ ...PANE, surface: 'desktop' })
  for (let i = 0; i < 3; i++) await ui.press({ key: 'refresh' })

  expect(limits[0]).toBe(40)
  expect(limits[1]).toBeGreaterThan(40)
  expect(limits[2]).toBe(limits[1])
  expect(Math.max(...sizes)).toBeLessThanOrEqual(40_000)
  await ui.unmount()
})

test('本会话那一行 60 秒内只读一次，本会话状态变了就重读', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [WORKTREE], { self: () => SELF })
  files.controls.isWindowOpen = true
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  on('session.state', (_, e) => ({ status: e.status }))
  await startSession($, on)
  const selfReads = () => calls.filter(tool => tool === 'get_session').length

  await clock.advance(1_500)
  expect(selfReads()).toBe(1)
  // 之后每 15 秒照常读列表，本会话那一行用上次的，满 60 秒才重读。
  await clock.advance(59_500)
  expect(calls.filter(tool => tool === 'list_sessions')).toHaveLength(4)
  expect(selfReads()).toBe(1)
  await clock.advance(500)
  expect(calls.filter(tool => tool === 'list_sessions')).toHaveLength(5)
  expect(selfReads()).toBe(2)

  await $.session.state({ status: 'waiting', waitingFor: 'permission prompt' })
  await clock.advance(1_500)
  expect(selfReads()).toBe(3)
})

test('快照里认不出的行跳过，版本或时间不对的整份不用', () => {
  const row = { id: 'a', title: 'A', project: 'p', isRunning: true, mark: 'working', lastActivityAt: NOW, link: 'https://x', starred: true }
  const good = snapshotOf({ version: 2, requestedAt: NOW, writtenAt: NOW, rows: [row, { id: 'b' }, null] })
  expect(good?.rows).toEqual([{ ...row, link: null }])
  expect(good).toMatchObject({ checkedAt: NOW, error: null })
  expect(snapshotOf({ version: 1, requestedAt: NOW, writtenAt: NOW, rows: [] })).toBeNull()
  expect(snapshotOf({ version: 2, writtenAt: NOW, rows: [] })).toBeNull()
  expect(snapshotOf('[]')).toBeNull()
  const withLimit = (listLimit: unknown) => snapshotOf({ version: 2, requestedAt: NOW, writtenAt: NOW, rows: [], listLimit })
  expect(withLimit(57)?.listLimit).toBe(57)
  for (const bad of [0, -3, 1.5, '57', null]) expect(withLimit(bad)).not.toHaveProperty('listLimit')
})

test('在运行的会话没跑着本插件时每 5 秒读一次列表，都停下后回到 15 秒一次', async ($, on) => {
  let sessions = [RUNNING]
  const { clock, calls, files } = setup(on, () => sessions)
  files.controls.isWindowOpen = true
  await startSession($, on)
  const lists = () => calls.filter(tool => tool === 'list_sessions').length

  await clock.advance(1_500)
  expect(lists()).toBe(1)
  await clock.advance(5_000)
  expect(lists()).toBe(2)
  await clock.advance(5_000)
  expect(lists()).toBe(3)

  sessions = [WORKTREE]
  await clock.advance(5_000)
  expect(lists()).toBe(4)
  await clock.advance(14_500)
  expect(lists()).toBe(4)
  await clock.advance(500)
  expect(lists()).toBe(5)
})

test('在运行的会话都跑着本插件时 15 秒读一次；有刚做完还没看的，两分钟内 5 秒读一次', async ($, on) => {
  let sessions = [RUNNING]
  const { clock, calls, files } = setup(on, () => sessions)
  files.controls.isWindowOpen = true
  // 它自己会马上报告变化：peers 文件一直是刚写过的。
  const report = () => {
    files.disk.set('/data/peers/local_a.json', '{}')
    files.mtimes.set('/data/peers/local_a.json', clock.now())
  }
  await startSession($, on)
  const lists = () => calls.filter(tool => tool === 'list_sessions').length

  report()
  await clock.advance(1_500)
  expect(lists()).toBe(1)
  await clock.advance(14_500)
  expect(lists()).toBe(1)
  report()
  // 第 16.5 秒读到它刚做完，之后 5 秒读一次；第 26.5 秒读的时候它做完已经过了两分钟，又回到 15 秒读一次。
  sessions = [RUNNING, { ...WORKTREE, mark: 'unread', minutesAgo: 95 / 60 }]
  await clock.advance(500)
  expect(lists()).toBe(2)
  await clock.advance(5_000)
  expect(lists()).toBe(3)
  await clock.advance(5_000)
  expect(lists()).toBe(4)
  report()
  await clock.advance(14_500)
  expect(lists()).toBe(4)
  await clock.advance(500)
  expect(lists()).toBe(5)
})

test('没人在看时每 15 秒只看窗口开没开和关注列表，不读快照也不写文件', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [RUNNING])
  putSnapshot(files, NOW, [WORKTREE])
  await startSession($, on)
  await clock.advance(MINUTE)

  // 第 1.5、16.5、31.5、46.5 秒；旧 stars.json 只看一次。
  const each = ['/data/window.alive', '/data/stars']
  expect(files.looks).toEqual(['/data/window.alive', '/data/stars.json', '/data/stars', ...each, ...each, ...each])
  expect(calls).toEqual([])
})

test('窗口开着、别的会话在读列表时，本会话每 15 秒只看关注和快照，续写自己的 peers 文件', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [RUNNING], { self: () => SELF })
  files.controls.isWindowOpen = true
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  putSnapshot(files, NOW, [RUNNING])
  await startSession($, on)
  await clock.advance(1_500)

  files.looks.length = 0
  putSnapshot(files, NOW + 15_000, [RUNNING])
  await clock.advance(15_000)
  expect(files.looks).toEqual(['/data/stars', '/data/snapshots', '/data/snapshots/id-other.json', PEER_FILE])
  expect(calls).toEqual(['get_session'])
})

test('读列表的会话写完快照不再读回来，只有自己在运行时也不看别人的 peers 文件', async ($, on) => {
  const { clock, calls, files } = setup(on, () => [WORKTREE], { self: () => SELF })
  files.controls.isWindowOpen = true
  on('session.surfaces', () => ({ value: ['desktop'] as const }))
  await startSession($, on)
  await clock.advance(1_500)

  files.looks.length = 0
  calls.length = 0
  await clock.advance(15_000)
  expect(files.looks).toEqual(['/data/stars', '/data/snapshots', '/data/stars', '/data/snapshots/id-s1.json', PEER_FILE])
  expect(calls).toEqual(['list_sessions'])
})

test('没变过的关注文件不重读', async ($, on) => {
  const star = (id: string, starred: boolean) => JSON.stringify({ version: 1, id, starred })
  const { clock, files } = setup(on, () => [RUNNING], {
    present: { '/data/stars/id-local_005fa.json': star('local_a', true), '/data/stars/id-local_005fb.json': star('local_b', false) },
  })
  await startSession($, on)
  const reads = () => files.looks.filter(path => path.startsWith('/data/stars/'))
  await clock.advance(MINUTE)
  expect(reads()).toEqual(['/data/stars/id-local_005fa.json', '/data/stars/id-local_005fb.json'])

  files.disk.set('/data/stars/id-local_005fa.json', star('local_a', false))
  files.mtimes.set('/data/stars/id-local_005fa.json', clock.now())
  files.looks.length = 0
  await clock.advance(MINUTE)
  expect(reads()).toEqual(['/data/stars/id-local_005fa.json'])
})

test('刚启动的会话照最新快照里写者算好的条数读，不从 40 条试起', async ($, on) => {
  const clock = mock.clock(on, { now: NOW })
  const files = fakeFiles(on, {}, () => clock.now())
  files.controls.isWindowOpen = true
  const limits: number[] = []
  on('mcp.call', (_, e) => {
    if (e.tool !== 'list_sessions') return result(`unknown tool ${e.tool}`, true)
    limits.push(Number(e.args?.limit))
    return result(JSON.stringify([rawOf(WORKTREE)], null, 2))
  })
  putSnapshot(files, NOW - MINUTE, [WORKTREE], 57)
  await startSession($, on)
  await clock.advance(1_500)

  expect(limits).toEqual([57])
  // 自己按这次结果的长度算出下次的条数，也写进快照给后启动的会话用。
  const own = snapshotOf(JSON.parse(files.disk.get('/data/snapshots/id-s1.json') ?? '{}'))
  expect(own?.listLimit).toBe(100)
})
