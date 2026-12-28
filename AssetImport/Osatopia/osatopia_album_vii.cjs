const fs = require('node:fs');
const { Resvg } = require('@resvg/resvg-js');
const path = require('node:path');
const crypto = require('node:crypto');
const [frames, icons] = process.argv.slice(2);
const digest = data => crypto.createHash('sha256').update(data).digest('hex');
const entries = {};
const seen = new Set();
const images = [];
for (let id=6981; id<=7137; id++) {
    if (id===7001 || (id>=7024 && id<=7028)) continue;
    const source = fs.readFileSync(path.join(frames, id+'.swf', '1.svg'));
    const img = new Resvg(source, { font: { loadSystemFonts: false } }).render();
    const png = img.asPng();
    const hash = digest(png);
    if (img.width!==120 || img.height!==120 || png.length<1024 || seen.has(hash))
        throw Error('Invalid portrait '+id);
    const key = 'album/Normal'+id;
    entries[key] = hash;
    seen.add(hash);
    images.push([key,png]);
}
const data = JSON.stringify(entries);
if (digest(data)!=='0ede8fba35d0c374c3f372b4b4967f6e667cb1733af3ee9089a0d9600b824995')
    throw Error('Rendering differs from the verified VII album');
console.log(images.length, digest(data));
fs.mkdirSync(path.join(icons,'album'), {recursive:true});
for (const [key,png] of images) fs.writeFileSync(path.join(icons,key+'.png'),png);
fs.writeFileSync(path.join(icons,'album.json'),data);
