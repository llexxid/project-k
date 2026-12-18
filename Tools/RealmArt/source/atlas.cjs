'use strict';
const {setup,lib,PNG,art,rig,motion,compact}=require('./setup.cjs'),fs=require('fs');
const {ceil,min,max,round,floor}=Math;
const save=require('./encode.cjs');
const cell=2, metadata={fps:16,scale:cell,clips:motion.clips.map(c=>({id:c.id,start:c.start/2,count:c.n/2})),frames:[]};
// Place rectangles in descending height, then first-fit across narrow valleys. Two pixels between sprites.
function pack(items,name,tex){
 const edges=[],pages=[];
 items.sort((a,b)=>b.h-a.h||b.w-a.w||a.frame-b.frame);
 for(const q of items){
  const W=q.w+2,H=q.h+2;let slot=null;
  for(let i=0;i<edges.length;i++){
   const cols=edges[i];
   for(let l=0;l+W<=2048;){
    let bottom=0,next=l+1;
    for(let j=l;j<l+W;j++)if(cols[j]>=bottom){bottom=cols[j];next=j+1}
    while(next<2048&&cols[next]===bottom)next++;
    if(bottom+H<=2048&&(!slot||bottom<slot.t))slot={p:i,l,t:bottom};
    l=next;
   }
   if(slot)break;
  }
  if(!slot){
   slot={p:edges.length,l:0,t:0};edges.push(new Uint16Array(2048));
   pages.push({w:0,h:0,q:[]});
  }
  const {p,l,t}=slot;edges[p].fill(t+H,l,l+W);
  let page=pages[p];page.w=max(page.w,l+W);page.h=max(page.h,t+H);
  page.q.push({item:q,x:l+1,y:t+1});
  Object.assign(metadata.frames[q.frame],tex?{fxSheet:p,fxX:l+1,fxY:t+1,fxW:q.w,fxH:q.h}:{sheet:p,x:l+1,y:t+1,w:q.w,h:q.h});
 }
 pages.forEach(({w,h,q},i)=>{
  const atlas=new PNG({width:ceil(w/4)*4,height:ceil(h/4)*4});let used=0;
  for(const {item,x,y} of q){PNG.bitblt(item.img,atlas,0,0,item.w,item.h,x,y);used+=item.w*item.h}
  save('deliver/'+name+i+'.png',atlas);
  console.log(name+i,atlas.width,atlas.height,q.length,round(100*used/w/h)+'% filled');
 });
 return pages.length;
}
(async()=>{
 const {stage,read}=await setup();let bodies=[],effects=[];
 for(let frame=0;frame<192;frame++){
  const {q,body,fx}=read(frame*2),a=q.a;
  if(frame===24)fs.writeFileSync('deliver/AshenCourt.png',stage.plate.toBuffer('image/png'));
  const s=compact(body,false),e=compact(fx,true);
  if(s.x0<=0||s.y0<=0||s.x0+s.w*2>=512||s.y0+s.h*2>=512)throw Error('dragon clipped '+frame);
  const X=x=>x-270+a.flyX,Y=y=>425-y-a.flyY;
  const entry={left:X(s.x0),top:Y(s.y0-rig.O),eyeX:X(q.eye[0]),eyeY:Y(q.eye[1]),mouthX:X(q.mouth[0]),mouthY:Y(q.mouth[1]),clawX:X(q.paw[0]),clawY:Y(q.paw[1]),fxSheet:-1,fxX:0,fxY:0,fxW:0,fxH:0,fxLeft:0,fxTop:0};
  if(e){
   if(e.x0<=0||e.y0<=0||e.x0+e.w*2>=640||e.y0+e.h*2>=640)throw Error('fx clipped '+frame);
   e.frame=frame;effects.push(e);entry.fxLeft=e.x0-130-270;entry.fxTop=425-e.y0;
  }
  metadata.frames.push(entry);s.frame=frame;bodies.push(s);
 }
 metadata.dragonCount=pack(bodies,'AshenDragon',false);metadata.fxCount=pack(effects,'AshenFx',true);
 fs.writeFileSync('deliver/AshenDragon.json',JSON.stringify(metadata));
})().catch(e=>{console.error(e);process.exitCode=1})
