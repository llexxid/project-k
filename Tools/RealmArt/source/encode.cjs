// Preserve the authored RGB entries exactly. Palette index zero is transparent.
const z=require('node:zlib'),fs=require('node:fs'),{PNG}=require('pngjs');
function u32(n){const s=Buffer.alloc(4);s.writeUInt32BE(n);return s}
function chunk(tag,payload){
 const bytes=Buffer.concat([Buffer.from(tag),payload]);
 return Buffer.concat([u32(payload.length),bytes,u32(z.crc32(bytes))])
}
module.exports=(path,im)=>{
 const {width:w,height:h,data}=im,ink=new Map(),colors=[],alpha=[],rows=Buffer.alloc((w+1)*h);
 for(let y=0;y<h;y++)for(let x=0;x<w;x++){
  const j=(y*w+x)*4,px=(data[j]<<24)|(data[j+1]<<16)|(data[j+2]<<8)|data[j+3];
  if(!ink.has(px)){ink.set(px,ink.size);colors.push(data[j],data[j+1],data[j+2]);alpha.push(data[j+3]);}
  if(ink.size>256){fs.writeFileSync(path,PNG.sync.write(im,{deflateLevel:9,deflateStrategy:0}));return}
  rows[y*(w+1)+x+1]=ink.get(px)
 }
 const header=Buffer.concat([u32(w),u32(h),Buffer.from([8,3,0,0,0])]);
 const result=Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),chunk('IHDR',header),chunk('PLTE',Buffer.from(colors)),chunk('tRNS',Buffer.from(alpha)),chunk('IDAT',z.deflateSync(rows,{level:9})),chunk('IEND',Buffer.alloc(0))]);
 const check=PNG.sync.read(result);
 if(!Buffer.from(data).equals(check.data))throw Error('palette mismatch '+path);
 fs.writeFileSync(path,result);
};
