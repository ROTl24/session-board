// 画窗口程序的图标 window/app.ico：一扇窗，人物趴在窗台上往外看。人物的矢量图在 character.svg。
// 每个尺寸各画一遍，窗框、窗棂、窗台和小图的五官都落在整像素上，任务栏里 24 像素的图标才看得清。
// 用法：node build.js [输出文件]。矢量图用系统自带的 Edge 画成位图。
const { execFileSync } = require('child_process')
const fs = require('fs')
const os = require('os')
const path = require('path')

const character = fs.readFileSync(path.join(__dirname, 'character.svg'), 'utf8').match(/<svg[^>]*>([\s\S]*)<\/svg>/)[1]
const skin = '#FFEFE6'

// 任务栏、资源管理器和桌面在各种缩放比例下会用到的尺寸。
const sizes = [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256]

// 60 像素以下的人物，单位都是像素。左右对称的只写右边的，gap 是离竖直中线多远。
// width 人物宽，flower 花心的位置，line 描边颜色，face 脸 [半宽, 下巴的 y]，mouth 嘴 [y, 半宽]，
// lid 眼皮 [gap, y, 宽, 厚]，eye 眼眶 [宽, 高]，iris 虹膜 [宽, 上半高, 下半高]，hand 手 [gap, y, 宽, 高, 描边粗细]。
const faces = {
  16: { width: 14.6, flower: [11.5, 5.5], line: '#7A3C28', face: [4, 15], mouth: [13, 1], lid: [1, 9, 3, 1], eye: [2, 2], iris: [2, 1, 1], hand: [2.5, 13.5, 3, 2, 0.8] },
  20: { width: 17.4, flower: [14.5, 8.5], line: '#6B3220', face: [5, 18], mouth: [16, 2], lid: [1, 12, 4, 1], eye: [4, 3], iris: [2, 1, 1.6], hand: [3.5, 16.5, 3, 3, 1] },
  24: { width: 20.6, flower: [17.5, 9.5], line: '#6B3220', face: [6, 22], mouth: [19, 2], lid: [1, 14, 5, 1], eye: [4, 4], iris: [2, 1, 2.2], hand: [4.5, 19.5, 4, 3, 1] },
  30: { width: 25, flower: [21.5, 11.5], line: '#5C2A19', face: [7, 27], mouth: [23, 2], lid: [1, 17, 6, 1], eye: [5, 5], iris: [3, 2, 2.2], hand: [4.5, 24.5, 5, 4, 1] },
  32: { width: 26.4, flower: [22.5, 12.5], line: '#5C2A19', face: [8, 29], mouth: [24, 2], lid: [2, 18, 6, 1], eye: [5, 5], iris: [3, 2, 2.2], hand: [4.5, 26.5, 6, 4, 1] },
  36: { width: 30, flower: [25, 13], line: '#4A2115', face: [9, 32], mouth: [27, 2], lid: [2, 20, 7, 1], eye: [6, 6], iris: [4, 2, 3], hand: [5.5, 29.5, 6, 5, 1] },
  40: { width: 33.4, flower: [28.5, 15.5], line: '#4A2115', face: [10, 36], mouth: [31, 2], lid: [2, 22.5, 8, 1.5], eye: [7, 6], iris: [5, 2, 3], hand: [5.5, 32.5, 7, 5, 1.2] },
  48: { width: 39.8, flower: [34.5, 18.5], line: '#3A1A0F', face: [12, 43], mouth: [37, 3], lid: [3, 27.5, 9, 1.5], eye: [8, 7], iris: [6, 2, 4], hand: [7, 39, 8, 6, 1.6] },
}

/** 上面平、下面两个圆角的形状。 */
function cup(x, y, width, height, radius) {
  return `M${x} ${y}h${width}v${height - radius}a${radius} ${radius} 0 0 1 ${-radius} ${radius}h${2 * radius - width}a${radius} ${radius} 0 0 1 ${-radius} ${-radius}z`
}

/** 小图：头发和花用简化的矢量图，脸按整像素另画。 */
function small(s) {
  const { width, flower, line, face, mouth, lid, eye, iris, hand } = faces[s]
  const middle = s / 2
  const unit = s / 24
  const scale = width / 552
  const place = `translate(${flower[0] - 419.6 * scale} ${flower[1] - 193.9 * scale}) scale(${scale})`
  const both = shape => `${shape}<g transform="translate(${s}) scale(-1 1)">${shape}</g>`
  const [x, y, lidWidth, lidHeight] = [middle + lid[0], ...lid.slice(1)]
  // 眼皮外侧往下垂的一截。
  const lash = Math.max(1, Math.round(unit * 0.8))
  const drop = Math.round(unit)
  const irisX = x + Math.floor((eye[0] - iris[0]) / 2)
  const irisY = y + lidHeight
  const m = mouth[1]
  return {
    body: `<g transform="${place}"><use href="#outline" fill="${line}"/><use href="#hair"/></g>
<path fill="${skin}" d="${cup(middle - face[0], y, 2 * face[0], face[1] - y, 4 * unit)}"/>
<path fill="#F4946C" transform="translate(${middle - face[0]} ${y}) scale(${face[0] / 6} ${unit})" d="M0-1h12v1.2l-1 .3-2.4-1.5-2.7 3.4L3.4-1 1 .6l-1-.4z"/>
${both(`<path fill="#24110A" fill-rule="nonzero" d="M${x} ${y}h${lidWidth}v${lidHeight + drop}h${-lash}v${-drop}H${x}z${cup(x, y, eye[0], lidHeight + eye[1], Math.min(eye[0] / 2, eye[1] - 0.5))}"/>
<path fill="#EE7B35" d="M${irisX} ${irisY}h${iris[0]}v${iris[1]}h${-iris[0]}z"/><path fill="#FFC568" d="${cup(irisX, irisY + iris[1], iris[0], iris[2], iris[0] / 2)}"/>`)}
<path fill="#A5563C" d="M${middle - m} ${mouth[0]}h1v1h${2 * m - 2}v-1h1v1h-1v1h${2 - 2 * m}v-1h-1z"/>
<g transform="${place}"><use href="#flower"/></g>`,
    hands: both(`<rect x="${middle + hand[0]}" y="${hand[1]}" width="${hand[2]}" height="${hand[3]}" rx="${s < 30 ? 1.1 : hand[3] / 2}" fill="${skin}" stroke="${line}" stroke-width="${hand[4]}"/>`),
  }
}

/** 大图：整个人物都用矢量图，长度按 256 像素时的尺寸写。 */
function large(s, border, sill) {
  const n = s / 256
  const width = s - 2 * border - 9 * n
  const scale = width / 552
  const left = (s - width) / 2
  // 上下挪不到一个像素，让眼皮的下沿（矢量图里的 354）落在整像素上。
  const top = Math.round(sill - width + 9 * n + 354 * scale) - 354 * scale
  const hand = x => `<g transform="translate(${left + x * scale} ${sill - n}) scale(${n})" stroke="#1C0E09"><ellipse rx="22.4" ry="19" fill="${skin}" stroke-width="7.4"/><path d="M-6.5 17v-6.5M6.5 17v-6.5" stroke-width="4.2" stroke-linecap="round"/></g>`
  return {
    rays: `<path transform="scale(${n})" fill="#FFF" opacity=".3" d="M40-10L-30 130H4L74-10zM92-10L22 130H34L104-10zM214-10L154 130h30L244-10z"/>`,
    recess: `<filter id="soft"><feGaussianBlur stdDeviation="${3.2 * n}"/></filter><rect x="${border - 4 * n}" y="${border - 4 * n}" width="${s - 2 * border + 8 * n}" height="${1.1 * s}" rx="${62 * n - border}" fill="none" stroke="#2F6C8C" stroke-opacity=".5" stroke-width="${7 * n}" filter="url(#soft)"/>`,
    body: `<use href="#full" transform="translate(${left} ${top}) scale(${scale})"/>`,
    hands: hand(168.5) + hand(401),
  }
}

function draw(s) {
  const n = s / 256
  const pixels = length => Math.max(1, Math.round(length * n))
  const border = pixels(15)
  const sill = s - Math.floor(30 * n)
  const bar = pixels(13)
  const edge = Math.max(1, 1.5 * n)
  const { rays = '', recess = '', body, hands } = faces[s] ? small(s) : large(s, border, sill)
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${s}" height="${s}" viewBox="0 0 ${s} ${s}" fill-rule="evenodd"><defs>${character}
<linearGradient id="frame" x2="0" y2="1"><stop stop-color="#FFF"/><stop offset="1" stop-color="#EDE6DD"/></linearGradient>
<linearGradient id="sky" x2="0" y2="1"><stop stop-color="#86C5E6"/><stop offset="1" stop-color="#D9F0F5"/></linearGradient>
<clipPath id="tile"><rect width="${s}" height="${s}" rx="${58 * n}"/></clipPath>
<clipPath id="glass"><rect x="${border}" y="${border}" width="${s - 2 * border}" height="${s}" rx="${58 * n - border}"/></clipPath></defs>
<g clip-path="url(#tile)"><rect width="${s}" height="${s}" fill="url(#frame)"/>
<g clip-path="url(#glass)"><rect width="${s}" height="${s}" fill="url(#sky)"/>${rays}
<path fill="#FFF" fill-rule="nonzero" d="M${Math.ceil((s - bar) / 2)} 0h${bar}v${s}h${-bar}zM0 ${pixels(88)}h${s}v${bar}H0z"/>${recess}</g>
${body}
<rect y="${sill}" width="${s}" height="${s - sill}" fill="url(#frame)"/>${hands}</g>
<rect x="${edge / 2}" y="${edge / 2}" width="${s - edge}" height="${s - edge}" rx="${58 * n - edge / 2}" fill="none" stroke="#3B2414" stroke-opacity=".1" stroke-width="${edge}"/></svg>`
}

/** 用无界面的 Edge 把矢量图画成位图，每张返回 PNG 和原始的 RGBA。 */
function rasterize(drawings) {
  const work = fs.mkdtempSync(path.join(os.tmpdir(), 'session-board-icon-'))
  const page = path.join(work, 'icon.html')
  fs.writeFileSync(page, `<meta charset="utf-8">${drawings.map(svg => `<img src="data:image/svg+xml;base64,${Buffer.from(svg).toString('base64')}">`).join('')}
<script>onload = () => {
  document.documentElement.textContent = JSON.stringify([...document.images].map(image => {
    const canvas = document.createElement('canvas')
    const size = canvas.width = canvas.height = image.naturalWidth
    const context = canvas.getContext('2d')
    context.drawImage(image, 0, 0)
    const rgba = Array.from(context.getImageData(0, 0, size, size).data, value => String.fromCharCode(value)).join('')
    return { size, png: canvas.toDataURL().split(',')[1], rgba: btoa(rgba) }
  }))
}</script>`)
  const edge = path.join(process.env['ProgramFiles(x86)'], 'Microsoft', 'Edge', 'Application', 'msedge.exe')
  const dom = execFileSync(edge, ['--headless', '--disable-gpu', '--no-first-run', `--user-data-dir=${path.join(work, 'profile')}`, '--dump-dom', page], { encoding: 'utf8', maxBuffer: 1 << 26, stdio: ['ignore', 'pipe', 'ignore'] })
  fs.rmSync(work, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
  return JSON.parse(dom.slice(dom.indexOf('['), dom.lastIndexOf(']') + 1))
    .map(({ size, png, rgba }) => ({ size, png: Buffer.from(png, 'base64'), rgba: Buffer.from(rgba, 'base64') }))
}

/** ICO 里的 32 位位图：行从下往上，颜色是 BGRA，后面跟一份全 0 的 AND 掩码。 */
function bitmap({ size, rgba }) {
  const header = Buffer.alloc(40)
  header.writeUInt32LE(40, 0)
  header.writeInt32LE(size, 4)
  header.writeInt32LE(size * 2, 8)
  header.writeUInt16LE(1, 12)
  header.writeUInt16LE(32, 14)
  const pixels = Buffer.concat(Array.from({ length: size }, (_, y) => rgba.subarray((size - 1 - y) * size * 4, (size - y) * size * 4)))
  for (let i = 0; i < pixels.length; i += 4) [pixels[i], pixels[i + 2]] = [pixels[i + 2], pixels[i]]
  return Buffer.concat([header, pixels, Buffer.alloc(Math.ceil(size / 32) * 4 * size)])
}

const images = rasterize(sizes.map(draw)).map(image => ({ size: image.size, data: image.size < 64 ? bitmap(image) : image.png }))
const directory = Buffer.alloc(6 + 16 * images.length)
directory.writeUInt16LE(1, 2)
directory.writeUInt16LE(images.length, 4)
let offset = directory.length
images.forEach(({ size, data }, i) => {
  const entry = 6 + 16 * i
  directory.writeUInt8(size % 256, entry)
  directory.writeUInt8(size % 256, entry + 1)
  directory.writeUInt16LE(1, entry + 4)
  directory.writeUInt16LE(32, entry + 6)
  directory.writeUInt32LE(data.length, entry + 8)
  directory.writeUInt32LE(offset, entry + 12)
  offset += data.length
})
fs.writeFileSync(process.argv[2] || path.join(__dirname, '..', '..', 'window', 'app.ico'), Buffer.concat([directory, ...images.map(image => image.data)]))
