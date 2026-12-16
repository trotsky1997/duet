// Neutral luminance texture with a fixed seed.
const {deflateSync,crc32}=require('node:zlib');
const n=464,buf=Buffer.alloc(n*(n+1));
let seed=741;
for(let i=0;i<buf.length;i++)if(i%(n+1)) {
 seed=Math.imul(seed,1664525)+1013904223|0;
 buf[i]=seed>>>24;
}
function u32(x){let b=Buffer.alloc(4);b.writeUInt32BE(x);return b}
function chunk(n,x){let b=Buffer.concat([Buffer.from(n),x]);return Buffer.concat([u32(x.length),b,u32(crc32(b))])}
require('fs').writeFileSync('public/texture.png',Buffer.concat([
Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',Buffer.concat([u32(n),u32(n),Buffer.from([8,0,0,0,0])])),
chunk('IDAT',deflateSync(buf)),chunk('IEND',Buffer.alloc(0))]));
