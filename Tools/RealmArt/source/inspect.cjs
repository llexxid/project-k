'use strict';
const {setup,lib,PNG,art,rig,save,motion,compact}=require('./setup.cjs'),fs=require('fs'),assert=require('assert');
const data=require('../deliver/AshenDragon.json');
const load=name=>lib.loadImage('deliver/'+name+'.png');
(async()=>{
 const body=await Promise.all(Array.from({length:data.dragonCount},(_,i)=>load('AshenDragon'+i)));
 const fx=await Promise.all(Array.from({length:data.fxCount},(_,i)=>load('AshenFx'+i)));
 const map=await load('AshenCourt');
 const c=lib.createCanvas(360,640),ctx=c.getContext('2d');
 const p=lib.createCanvas(1080,870),q=p.getContext('2d');
 const head=lib.createCanvas(1080,620),h=head.getContext('2d');
 const strip=lib.createCanvas(1080,392),u=strip.getContext('2d');
 for(let g of [ctx,q,h,u])g.imageSmoothingEnabled=false;
 const keys=[24,40,69,92,97,101,118,124,139];let n=0;
 let hash=[],checks=0;
 const {read}=await setup();
 function checkCell(s,p,x,y,w,t){
   const a=lib.createCanvas(w,t),g=a.getContext('2d');
   g.drawImage(s,x,y,w,t,0,0,w,t);
   const b=g.getImageData(0,0,w,t).data;
   for(let i=0;i<b.length;i+=4){
    if(!p.img.data[i+3]){assert(!b[i+3]);continue}
    assert(b[i+3]===p.img.data[i+3]);
    for(let j=0;j<3;j++)assert(Math.abs(b[i+j]-p.img.data[i+j])<=Math.ceil(256/p.img.data[i+3]))
   }
   checks++;
 }
 for(let i=0;i<192;i++){
  const r=data.frames[i];
  if(process.argv.includes('--verify')){
    const s=read(i*2),a=compact(s.body,false),b=compact(s.fx,true);
    checkCell(body[r.sheet],a,r.x,r.y,r.w,r.h);
    if(b)checkCell(fx[r.fxSheet],b,r.fxX,r.fxY,r.fxW,r.fxH);else assert(r.fxSheet===-1)
  }
  ctx.drawImage(map,0,0);ctx.fillStyle='#281f1e77';ctx.beginPath();ctx.ellipse(273,414,141,19,0,0,Math.PI*2);ctx.fill();
  ctx.drawImage(body[r.sheet],r.x,r.y,r.w,r.h,270+r.left,425-r.top,r.w*2,r.h*2);
  if(r.fxSheet>=0)ctx.drawImage(fx[r.fxSheet],r.fxX,r.fxY,r.fxW,r.fxH,270+r.fxLeft,425-r.fxTop,r.fxW*2,r.fxH*2);
  if(keys.includes(i)){
   const k=keys.indexOf(i);
   q.drawImage(c,0,161,360,290,k%3*360,Math.floor(k/3)*290,360,290);
   h.drawImage(c,270+r.eyeX-65,425-r.eyeY-67,120,100,k%3*360,Math.floor(k/3)*206,360,200);
  }
  if(i===24||i===97||i===127)u.drawImage(c,0,96,360,392,i===24?0:i===97?360:720,0,360,392);
  if(process.argv.includes('--film'))fs.writeFileSync('review/dragon-'+String(i).padStart(3,'0')+'.png',c.toBuffer('image/png'));
 }
 fs.writeFileSync('review/dragon-preview.png',p.toBuffer('image/png'));
 fs.writeFileSync('review/crown-preview.png',head.toBuffer('image/png'));
 fs.writeFileSync('review/dragon-finished.png',strip.toBuffer('image/png'));
 if(checks){console.log({checks});fs.writeFileSync('review/dragon-checks.json',JSON.stringify({checks}))}
})();
