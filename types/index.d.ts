/** 桌面应用侧边栏给会话打的标记，来自会话管理工具的 `state`。 */
export type SessionMark = 'needs_input' | 'failed' | 'working' | 'unread' | 'idle'

/** 看板里的一行：一个会话在最近一次刷新时的样子。 */
export type BoardRow = {
  id: string
  title: string
  /** 项目名：工作目录的最后一级；worktree 取仓库名；应用临时目录记为「无文件夹」。 */
  project: string
  isRunning: boolean
  /** 侧边栏标记；应用说不上来时为 null，这时只按 isRunning 分组。 */
  mark: SessionMark | null
  /** 最后活动时间，毫秒时间戳；读不到时为 0。 */
  lastActivityAt: number
  /** 应用提供的 claude:// 跳转链接；组织关闭了链接时为 null。 */
  link: string | null
}

/** 看板分组，按这个顺序显示。 */
export type BoardGroup = 'waiting' | 'failed' | 'running' | 'done' | 'stopped'

/** 最近一次刷新的结果。 */
export type BoardData = {
  rows: BoardRow[]
  /** 刷新时间，毫秒时间戳；从未刷新过为 0。 */
  fetchedAt: number
  /** 最近一次刷新失败的原因；成功时为 null。 */
  error: string | null
}

export type BoardFilter = 'all' | 'starred'

/** 旧版 board.json 的兼容格式；新版写者复用其时间和行语义。 */
export type BoardSnapshot = {
  version: 1
  /** 最后一次读到会话列表的时间，毫秒时间戳；窗口据此判断数据是否过期。 */
  writtenAt: number
  /** 最后一次去读的时间。读成功时等于 writtenAt；读失败时只更新它和 error。 */
  checkedAt: number
  /** 最后一次读失败的原因，读成功时是 null。窗口在数据过期时显示它。 */
  error: string | null
  rows: Array<BoardRow & { starred: boolean }>
}

/** 每个会话独占一个 snapshots 文件；失败只能修改自己上次成功的数据。 */
export type WriterSnapshot = Omit<BoardSnapshot, 'version'> & {
  version: 2
  /** 上次成功请求的开始时间，用于跨写者排除迟到的旧请求；writtenAt 仍是成功完成时间。 */
  requestedAt: number
  /** 写者按结果长度算出的、下次读会话列表的条数；刚启动的会话照它读。0.2.23 及更早的写者没有。 */
  listLimit?: number
}

/**
 * 每个会话自己写的实时动态 peers/<会话 id>.json。独立窗口拿它写卡片的第二行，
 * 并据此判断能不能从窗口停止这个会话（只有跑着本插件、正在干活的会话才能停）。
 */
export type PeerSnapshot = {
  version: 2
  /** 会话 id，和 BoardRow.id 一致。 */
  id: string
  /** 写入时间，毫秒时间戳；每次刷新都会重写，窗口据此判断这个会话的插件还在不在。 */
  at: number
  /** 主循环的这一轮是否还在跑。 */
  running: boolean
  /** 停止请求必须明确指定这一轮；旧版 peer 没有它时只展示动态，不开放停止。 */
  turnId: string | null
  /**
   * 这一轮正在做什么：“正在思考”“正在运行命令：…”“已搜索“…””“失败 · 读 …”，或模型刚说的一句话；
   * 停下来问你时是它问的第一个问题。没在跑时为空。
   */
  activity: string
  /** 最近一轮回复的第一行；新的一轮开始时清空，这一轮没说话就结束时一直是空的。 */
  answer: string
}

/** Claude 订阅的一档额度，照 get_usage 给的写。 */
export type QuotaWindow = {
  /** 应用给的英文名，比如 “5-hour limit”；窗口里换成中文。 */
  label: string
  /** 用掉了百分之几。 */
  percentUsed: number
  /** 什么时候恢复，ISO 时间；没给时为 null。 */
  resetsAt: string | null
}

/** quota.json：独立窗口开着时约每 2 分钟读一次。按量付费、没有额度时 windows 是空的。 */
export type QuotaFile = {
  version: 1
  /** 读的时间，毫秒时间戳。 */
  at: number
  windows: QuotaWindow[]
}

declare module 'claude-code' {
  interface PluginState {
    'session-board': {
      data: Shaped<BoardData>
      filter: BoardFilter
      /** 最近成功合并的关注 ID；stars/<ID>.json 覆盖旧 stars.json 的基线。 */
      stars: Shaped<string[]>
    }
  }
}
