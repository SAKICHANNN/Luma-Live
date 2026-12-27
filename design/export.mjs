import { Resvg } from '@resvg/resvg-js'
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { dirname } from 'node:path'
import assert from 'node:assert/strict'

process.chdir(fileURLToPath(new URL('..', import.meta.url)))
const checking = process.argv.includes('--check')
function asset(file, data) {
  if (checking) {
    assert.ok(readFileSync(file).equals(data), 'Stale icon asset: ' + file)
  } else {
    mkdirSync(dirname(file), {recursive:true})
    writeFileSync(file,data)
  }
}
const svg = readFileSync('design/luma.svg','utf8')
const defs = svg.slice(svg.indexOf('<defs>'), svg.indexOf('</defs>') + 7)
const use = (id, scale=1) =>
  `<use transform="translate(50 50) scale(${scale}) translate(-50 -50)" xlink:href="#${id}"/>`

function render(body, size, definitions=defs, height=size, bounds='0 0 100 100') {
  const input = `<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"
    width="${size}" height="${height}" viewBox="${bounds}">${definitions}${body}</svg>`
  return new Resvg(input, {font:{loadSystemFonts:false}}).render()
}

// The .ico directory contains individually rendered PNG images. At taskbar sizes,
// reserve more space for the picture and keep fine reflective edges from merging.
const sizes = [16,20,24,30,32,36,40,44,48,60,64,72,80,96,128,256]
function badge(size) {
  if (size >= 48) return render(use('badge'),size)
  const scale = size <= 20 ? 1.18 : size <= 32 ? 1.11 : 1.06
  const body = `<g clip-path="url(#plating)">${use('field')}</g>` + use('photo',scale)
  const bold = defs.replace('stroke-width="1.47"', 'stroke-width="2.35"')
                   .replace('r="7" fill="url(#sun)"', 'r="7.8" fill="#fff"')
                   .replace('fill="url(#curl)"','fill="#fff"')
                   .replace(/<g clip-path="url\(#turnClip\)">[\s\S]*?<\/g>/,'')
  return render(body,size,bold)
}

function ico() {
  const header = Buffer.alloc(6 + 16*sizes.length)
  header.writeUInt16LE(1,2)
  header.writeUInt16LE(sizes.length,4)
  let offset = header.length
  const frames = sizes.map((size,i) => {
    const data = badge(size).asPng()
    assert.equal(data.readUInt32BE(16), size)
    assert.equal(data.readUInt32BE(20), size)
    const p = 6 + i*16
    header[p] = header[p+1] = size % 256
    header.writeUInt16LE(1,p+4)
    header.writeUInt16LE(32,p+6)
    header.writeUInt32LE(data.length,p+8)
    header.writeUInt32LE(offset,p+12)
    offset += data.length
    return data
  })
  return Buffer.concat([header,...frames])
}

const android = 'android/res/drawable-xxxhdpi'
const foreground = render(use('photo',0.696),432)
const background = render(use('field'),432)
const fg = foreground.pixels, bg = background.pixels
// The visible crop varies by launcher. Confine all painted pixels to the
// 66 dp diameter circle on the centred 108 dp drawing, including antialiasing.
let radius = 0
for(let y=0;y<432;y++) for(let x=0;x<432;x++) {
  const a = 4*(y*432+x)+3
  if(fg[a]) radius = Math.max(radius, Math.hypot(x-215.5,y-215.5)/4)
  assert.equal(bg[a],255)
}
assert.ok(radius>24 && radius<=33, 'Adaptive foreground outside safe zone: '+radius)
console.log('Android artwork radius',radius.toFixed(2),'dp')
asset(android+'/luma_foreground.png',foreground.asPng())
asset(android+'/luma_background.png',background.asPng())
// Android's title bar uses a 38 dp ImageView. Render at the common device
// densities rather than minifying the 256 px Windows source at draw time.
for (const [density, size] of [['mdpi',38],['hdpi',57],['xhdpi',76],['xxhdpi',114],['xxxhdpi',152]]) {
  const dir = 'android/res/drawable-' + density
  asset(dir+'/luma.png',badge(size).asPng())
}
asset('desktop/luma.ico',ico())
asset('desktop/luma.png',badge(256).asPng())
asset('desktop/hero.png',render(use('pair'),624,defs,432,'-20 -12 169 117').asPng())
if (!checking) asset('dist/Luma-icon.png',badge(512).asPng())
