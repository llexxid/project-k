'use strict';
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {createHash}=require('node:crypto');
const {PNG}=require('pngjs');
process.chdir(path.dirname(__dirname));
const data=require('../deliver/AshenDragon.json');
const artifacts={};
for(const name of fs.readdirSync('deliver').sort()){
 const file=fs.readFileSync('deliver/'+name);
 const info=artifacts[name]={bytes:file.length,sha256:createHash('sha256').update(file).digest('hex')};
 if(name.endsWith('.png')){
   const {width,height}=PNG.sync.read(file);
   assert(width<=2048&&height<=2048);
   Object.assign(info,{width,height});
 }
}
const clips=data.clips;
assert.deepEqual(clips.map(c=>c.id),['land','idle','roar','slash','breath','hit','exit']);
assert.equal(data.fps,16);assert.equal(data.scale,2);
let start=0;
for(const c of clips){assert.equal(c.start,start);assert(c.count>0);start+=c.count}
assert.equal(start,data.frames.length);
function verify(name,fx){
 let entries=0;
 const bySheet=[];
 for(const r of data.frames){
   const [page,x,y,w,h,l,t]=fx?[r.fxSheet,r.fxX,r.fxY,r.fxW,r.fxH,r.fxLeft,r.fxTop]:[r.sheet,r.x,r.y,r.w,r.h,r.left,r.top];
   if(fx&&page===-1){assert.equal(w+h,0);continue}
   assert([page,x,y,w,h].every(Number.isInteger));
   assert([l,t,r.eyeX,r.eyeY,r.clawX,r.clawY,r.mouthX,r.mouthY].every(Number.isFinite));
   const {width,height}=artifacts[name+page+'.png'];
   assert(x>0&&y>0&&w>0&&h>0&&x+w<width&&y+h<height);
   if(!bySheet[page])bySheet[page]=[];
   for(const a of bySheet[page])assert(x+w+2<=a.x||a.x+a.w+2<=x||y+h+2<=a.y||a.y+a.h+2<=y,'missing atlas gutter');
   bySheet[page].push({x,y,w,h});entries++;
 }
 assert.equal(bySheet.length,fx?data.fxCount:data.dragonCount);
 return entries;
}
const bodies=verify('AshenDragon',false),effects=verify('AshenFx',true);
const idle=clips.find(c=>c.id==='idle');
for(const frame of data.frames.slice(idle.start,idle.start+idle.count))
 assert.equal(frame.fxSheet,-1,'idle loop contains a one-shot landing effect');
assert.equal(require('../review/dragon-checks.json').checks,bodies+effects);
const icons=require('../review/relics-checks.json');
assert.equal(icons.length,16);icons.forEach((v,i)=>{assert.equal(v.id,i);assert.equal(v.unique,i===15?16:8)});
for(const name of ['AshenCourt','RebirthEssence','KingdomRelics']){
 const a=artifacts[name+'.png'];
 assert.deepEqual([a.width,a.height],{AshenCourt:[360,640],RebirthEssence:[768,48],KingdomRelics:[384,720]}[name]);
}
for(const [name,width,height] of [['ExperienceBook',48,48],['ExpeditionFrame',56,56],['ExpeditionRail',112,40],['ExpeditionPlate',42,26]]){
 const a=artifacts[name+'.png'];
 assert.deepEqual([a.width,a.height],[width,height]);
}
const summary={bodies,effects,relics:icons.length-1,iconFrames:icons.reduce((n,v)=>n+v.unique,0)};
fs.writeFileSync('review/manifest.json',JSON.stringify({summary,artifacts},null,2));
console.log('Verified',summary);
