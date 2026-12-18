const fs=require('fs'),lib=require('@napi-rs/canvas'),{PNG}=require('pngjs');
process.chdir(require('path').dirname(__dirname));
global.window=global;
for(let dir of ['deliver','review'])fs.mkdirSync(dir,{recursive:true});
const motion=require('./motions'),art=require('../assets/steel.json'),rig=require('./rig')(art,require('./crown'),motion.sample);
require('./weightfx');require('./fx');require('./scenery');
function save(path,p){fs.writeFileSync(path,PNG.sync.write(p,{deflateLevel:9}))}
function color(p,v){for(let j=0;j<4;j++)p[j]=v[j]}
function compact(p,fx){
 const w=p.width>>1,h=p.height>>1,r=new PNG({width:w,height:h});let x0=w,x1=-1,y0=h,y1=-1;
 const flames=['ee571a','ff8a1c','ffc536','fff47a','fffdd7','b5532f'].map(s=>s.match(/../g).map(x=>parseInt(x,16)));
 for(let y=0;y<h;y++)for(let x=0;x<w;x++){
  let a=0,red=0,g=0,b=0,hi=0;
  for(let i=0;i<4;i++){
   const j=((y*2+(i>>1))*w*2+x*2+(i&1))*4;
   let t=p.data[j+3];if(!t)continue;
   hi=Math.max(hi,t);
   red+=p.data[j]*t;g+=p.data[j+1]*t;b+=p.data[j+2]*t;a+=t;
  }
  if(a<(fx?42:510))continue;
  const palette=fx?flames:rig.palette;
  let d=Infinity,key=1;red/=a;g/=a;b/=a;
  for(let k=fx?0:1;k<palette.length;k++){
   const [R,G,B]=palette[k],e=2*(R-red)**2+3*(G-g)**2+2*(B-b)**2;
   if(e<d){d=e;key=k}
  }
  r.data.set([...palette[key],fx?Math.min(255,Math.round(a/3+.15*hi)):255],(x+y*w)*4);
  x0=Math.min(x0,x);x1=Math.max(x1,x);y0=Math.min(y0,y);y1=Math.max(y1,y);
 }
 if(x1<0)return null;
 const out=new PNG({width:x1-x0+1,height:y1-y0+1});
 PNG.bitblt(r,out,x0,y0,out.width,out.height,0,0);
 return {img:out,x0:x0*2,y0:y0*2,w:out.width,h:out.height}
}
async function setup(){
 const bg=await lib.loadImage('assets/courtyard.png');
 const stage=require('./stage')(rig,bg,lib.createCanvas,lib.ImageData,null,AshFX,AshScenery,null);
 function read(frame){
  let q=stage.render(frame,{soldiers:false,hud:false}),f=stage.effects;
  return {q,body:{data:rig.paint(q.pixels),width:512,height:512},fx:{data:f.getContext('2d').getImageData(0,0,640,640).data,width:640,height:640}}
 }
 return {stage,read}
}
module.exports={setup,lib,PNG,art,rig,save,motion,compact};
