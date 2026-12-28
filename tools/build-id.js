// 按插件 buildWindow 的算法算出构建号，让这里编译出的 exe 和插件以后找的是同一个文件。
// 用法：node build-id.js <window 目录>
const fs = require('fs')
const path = require('path')
const folder = process.argv[2]
const names = ['App.cs', 'Board.cs', 'Storage.cs', 'Tools.cs', 'Usage.cs', 'History.cs', 'Quota.cs', 'Tach.cs', 'Theme.cs', 'Native.cs', 'Ui.cs', 'Glass.cs', 'Composition.cs', 'MainWindow.cs', 'UsagePage.cs', 'IslandWindow.cs', 'Cards.cs', 'CardArt.cs', 'CardStage.cs', 'CardFace.cs', 'Pixels.cs', 'Bits.cs', 'Smash.cs', 'SmashPaint.cs', 'Sound.cs', 'StickerPage.cs', 'app.manifest', 'app.ico', 'stickers.png', 'cards.png', 'smash.png', 'names.ttf']
const salt = [
  '/nologo', '/target:winexe', '/optimize+', '/utf8output', '/codepage:65001', '/out:<out>', '/win32manifest:<manifest>', '/win32icon:<icon>',
  '/resource:stickers.png,stickers.png', '/resource:cards.png,cards.png', '/resource:smash.png,smash.png', '/resource:names.ttf,names.ttf',
  '/r:<fw>\\WPF\\PresentationFramework.dll', '/r:<fw>\\WPF\\PresentationCore.dll', '/r:<fw>\\WPF\\WindowsBase.dll',
  '/r:<fw>\\System.Xaml.dll',
  '/r:<fw>\\System.Runtime.dll', '/r:<fw>\\System.Runtime.WindowsRuntime.dll', '/r:<fw>\\System.Numerics.Vectors.dll',
  '/r:<winmd>\\Windows.Foundation.winmd', '/r:<winmd>\\Windows.UI.winmd',
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Xml.dll', '/r:System.Numerics.dll',
].join(' ')
const parts = [salt]
for (const name of names) parts.push(name, fs.readFileSync(path.join(folder, name), /\.(ico|png|ttf)$/.test(name) ? 'base64' : 'utf8'))
let hash = 0x811c9dc5
for (const byte of Buffer.from(parts.join('\0'), 'utf8')) hash = Math.imul(hash ^ byte, 0x01000193)
process.stdout.write((hash >>> 0).toString(16).padStart(8, '0'))
