const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const os = require('node:os')
const { spawnSync } = require('node:child_process')
const vm = require('node:vm')
const { DatabaseSync } = require('node:sqlite')
const { write } = require('../tools/demo/data.js')

const root = process.argv[2] || fs.mkdtempSync(path.join(os.tmpdir(), 'session-board-tooling-'))
fs.mkdirSync(root, { recursive: true })
let passed = 0
function test(name, run) {
  run()
  passed++
  console.log(`PASS ${name}`)
}

test('演示目录只能改写自身数据；切换场景清理旧 peer', () => {
  const dir = path.join(root, 'owned')
  write(dir, 'main')
  const read = file => JSON.parse(fs.readFileSync(path.join(dir, file)))
  assert.deepEqual(read('board.json').rows.map(row => row.id), ['demo-billing', 'demo-auth', 'demo-orders', 'demo-release'])
  assert.deepEqual(read('stars.json'), ['demo-billing', 'demo-auth', 'demo-orders', 'codex:demo-ci'])
  assert.deepEqual(read('quota.json').windows.map(window => window.percentUsed), [16, 65, 42])
  const running = JSON.parse(fs.readFileSync(path.join(dir, 'peers', 'demo-orders.json')))
  assert.equal(running.version, 2)
  assert.equal(running.turnId, 'demo-turn-demo-orders')
  const requests = () => fs.readFileSync(path.join(dir, 'projects', 'demo.jsonl'), 'utf8').trimEnd().split('\n').map(line => JSON.parse(line).message.id)
  assert.deepEqual(requests(), ['demo-used', 'demo-used-now'])
  const codex = () => {
    const db = new DatabaseSync(path.join(dir, 'home', '.codex', 'state_1.sqlite'), { readOnly: true })
    const ids = db.prepare('SELECT id FROM threads').all().map(row => row.id)
    db.close()
    return ids
  }
  assert.deepEqual(codex(), ['demo-users', 'demo-gateway', 'demo-ci'])
  const rules = fs.readFileSync(path.resolve(__dirname, '../window/Cards.cs'), 'utf8')
  assert.ok(read('cards.json').owned.every(key => rules.includes(`"${key}"`)), '抽到过的贴纸窗口都认得')
  const days = read('usage-days.json').claude
  assert.ok(Object.keys(days.days).length > 200 && Object.keys(days.days).every(day => day <= days.through), '过去每天的用量到昨天为止')
  fs.writeFileSync(path.join(dir, 'window.json'), 'window preferences')
  write(dir, 'calm')
  assert.deepEqual(fs.readdirSync(path.join(dir, 'peers')), ['demo-orders.json'])
  assert.deepEqual(requests(), ['demo-used'], '没有会话在运行时，最近也没有请求')
  assert.deepEqual(codex(), ['demo-ci'])
  write(dir, 'empty')
  for (const file of ['board.json', 'stars.json', 'quota.json', 'cards.json']) assert.equal(fs.existsSync(path.join(dir, file)), false)
  assert.deepEqual(fs.readdirSync(path.join(dir, 'peers')), [])
  assert.deepEqual(codex(), [])
  assert.equal(fs.readFileSync(path.join(dir, 'window.json'), 'utf8'), 'window preferences')
})

test('窗口写入新版覆盖记录后拒绝重写场景，旧基线保持原样', () => {
  for (const name of ['snapshots', 'stars', 'requests-v2']) {
    const dir = path.join(root, `protocol-${name}`)
    write(dir, 'main')
    const before = fs.readFileSync(path.join(dir, 'board.json'), 'utf8')
    fs.mkdirSync(path.join(dir, name))
    fs.writeFileSync(path.join(dir, name, 'sentinel.json'), 'window state')
    assert.throws(() => write(dir, 'calm'), /请使用新的模拟数据目录/)
    assert.equal(fs.readFileSync(path.join(dir, 'board.json'), 'utf8'), before)
    assert.equal(fs.readFileSync(path.join(dir, name, 'sentinel.json'), 'utf8'), 'window state')
  }
})

test('已有非演示数据原样保留', () => {
  const dir = path.join(root, 'real-data-sentinel')
  fs.mkdirSync(path.join(dir, 'peers'), { recursive: true })
  fs.writeFileSync(path.join(dir, 'board.json'), 'real board')
  fs.writeFileSync(path.join(dir, 'peers', 'real.json'), 'real peer')
  assert.throws(() => write(dir, 'main'), /拒绝覆盖非空目录/)
  assert.equal(fs.readFileSync(path.join(dir, 'board.json'), 'utf8'), 'real board')
  assert.equal(fs.readFileSync(path.join(dir, 'peers', 'real.json'), 'utf8'), 'real peer')
})

test('标记目录内的非演示 peer 和会话记录也不能被删', () => {
  for (const file of ['peers/foreign.json', 'projects/foreign.jsonl']) {
    const dir = path.join(root, `foreign-${path.dirname(file)}`)
    write(dir, 'main')
    const before = fs.readFileSync(path.join(dir, 'board.json'), 'utf8')
    fs.writeFileSync(path.join(dir, file), 'keep')
    assert.throws(() => write(dir, 'empty'), /非模拟数据/)
    assert.equal(fs.readFileSync(path.join(dir, 'board.json'), 'utf8'), before)
    assert.equal(fs.readFileSync(path.join(dir, file), 'utf8'), 'keep')
  }
})

test('链接边界在写入前被拒绝（模拟 lstat，不要求创建链接权限）', () => {
  const target = path.join(root, 'junction-target')
  write(target, 'main')
  const alias = path.join(root, 'junction-alias')
  const dir = path.join(root, 'linked-peers')
  write(dir, 'empty')
  const links = new Set([alias, path.join(dir, 'peers')])
  const fakeFs = {
    ...fs,
    existsSync: file => links.has(file) || fs.existsSync(file),
    lstatSync: file => links.has(file) ? { isSymbolicLink: () => true, isDirectory: () => true } : fs.lstatSync(file),
  }
  const module = { exports: {} }
  vm.runInNewContext(fs.readFileSync(path.resolve(__dirname, '../tools/demo/data.js'), 'utf8'), {
    require: name => name === 'fs' ? fakeFs : require(name), module, process,
  })
  assert.throws(() => module.exports.write(alias, 'empty'), /不能是链接/)
  assert.throws(() => module.exports.write(dir, 'empty'), /peers 不是普通目录/)
  assert.equal(fs.existsSync(path.join(target, 'peers', 'demo-orders.json')), true)
})

test('看板真正的数据目录在创建文件之前被拒绝', () => {
  const home = path.join(root, 'fake-home')
  fs.mkdirSync(home)
  for (const dir of ['.claude/plugins/data/session-board-session-board', '.session-board']) {
    const result = spawnSync(process.execPath, [path.resolve(__dirname, '../tools/demo/data.js'), path.join(home, dir), 'main'], {
      env: { ...process.env, HOME: home, USERPROFILE: home }, encoding: 'utf8',
    })
    assert.notEqual(result.status, 0)
    assert.match(result.stderr, /不能写入真实的 Claude 配置或看板数据目录/)
  }
  assert.deepEqual(fs.readdirSync(home), [])
})

test('无效场景不会创建目录', () => {
  const dir = path.join(root, 'invalid')
  assert.throws(() => write(dir, '__proto__'), /没有这个场景/)
  assert.equal(fs.existsSync(dir), false)
})
console.log(`${passed} passed`)
