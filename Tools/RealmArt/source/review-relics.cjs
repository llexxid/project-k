'use strict';
const fs = require('node:fs'), path = require('node:path');
const {createCanvas,GlobalFonts,loadImage}=require('@napi-rs/canvas');
const names=require('../review/relics-checks.json');
process.chdir(path.dirname(__dirname));
if(fs.existsSync('C:/Windows/Fonts/malgun.ttf'))GlobalFonts.registerFromPath('C:/Windows/Fonts/malgun.ttf','Malgun');

const paper='#efe2c3', bronze='#a37d49', dark='#211c18', gold='#f3c976';
function board(w,h){
 const canvas=createCanvas(w,h),g=canvas.getContext('2d');
 g.imageSmoothingEnabled=false;
 const rect=(x,y,width,height,color)=>{
   g.fillStyle=color;g.fillRect(x,y,width,height);
 };
 const label=(value,x,y,size,color=paper,align='center')=>{
   g.fillStyle=color;g.font='bold '+size+'px Malgun';g.textAlign=align;
   g.fillText(value,x,y);
 };
 const sprite=(sheet,id,f,x,y,scale)=>{
   g.drawImage(sheet,48*f,48*id,48,48,x,y,48*scale,48*scale);
 };
 const tile=(sheet,id,f,x,y,scale,fill=paper)=>{
   const size=48*scale;
   rect(x-4,y-4,size+8,size+8,bronze);
   rect(x-2,y-2,size+4,size+4,dark);
   rect(x,y,size,size,fill);
   sprite(sheet,id,f,x,y,scale);
 };
 const save=name=>fs.writeFileSync('review/'+name+'.png',canvas.toBuffer('image/png'));
 rect(0,0,w,h,dark);
 return {rect,label,sprite,tile,save};
}
(async()=>{
 const sheet=await loadImage('deliver/KingdomRelics.png'),clock=await loadImage('deliver/RebirthEssence.png');
 const frame=(id,f)=>id===5||id===14?Math.floor(f/2):f%8;
 for(let f=0;f<16;f++){
   const c=board(1110,858);
   c.label('왕국의 유물',28,66,35,gold,'left');
   c.label(names[15].name,969,61,23,paper,'right');
   c.sprite(clock,0,f,984,4,2);
   c.rect(26,105,1058,2,bronze);
   for(let n=0;n<15;n++){
     const x=32+n%5*214,y=129+Math.floor(n/5)*241;
     c.tile(sheet,n,frame(n,f),x,y,4);
     c.label(names[n].name,x+96,y+222,19);
   }
   c.save('catalog-'+f);
   const mining=board(888,332);
   for(const [i,n] of [12,13,14].entries()){
     const x=28+296*i;
     mining.tile(sheet,n,frame(n,f),x,20,5);
     mining.label(names[n].name,x+120,302,24,gold);
   }
   mining.save('mining-'+f);
   const watch=board(320,320);
   watch.tile(clock,0,f,16,16,6);
   watch.save('watch-'+f);
   const focus=board(1152,336);
   for(const [i,n] of [0,1,3,5].entries()){
     const x=24+288*i;
     focus.tile(sheet,n,frame(n,f),x,16,5);
     focus.label(names[n].name,x+120,304,24,gold);
   }
   focus.save('focus-'+f);
 }
 const tiles=board(1152,2160);
 for(let x=0;x<8;x++)for(let y=0;y<15;y++){
   tiles.rect(x*144,y*144,144,144,x%2?'#45372b':dark);
   tiles.sprite(sheet,y,x,x*144,y*144,3);
 }
 tiles.save('motion-tiles');
 const time=board(1152,288);
 for(let f=0;f<16;f++){
   const x=(f%8)*144,y=Math.floor(f/8)*144;
   time.rect(x,y,144,144,f%2?'#45372b':dark);
   time.sprite(clock,0,f,x,y,3);
 }
 time.save('watch-tiles');

 // An optional unmodified export is used only for direct before/after comparisons.
 if(fs.existsSync('original/KingdomRelics.png')&&fs.existsSync('original/RebirthEssence.png')){
   const old=await loadImage('original/KingdomRelics.png'),essence=await loadImage('original/RebirthEssence.png');
   for(let f=0;f<16;f++){
     const pair=board(1116,1016);
     pair.label('왕국의 유물',36,52,32,gold,'left');
     pair.label('왼쪽은 기존 원화, 오른쪽은 수정 원화입니다.',36,93,19,paper,'left');
     pair.label('시간의 티끌',791,67,23,gold,'right');
     pair.tile(essence,0,essence.width===768?f:0,823,14,2);pair.tile(clock,0,f,961,14,2);
     pair.rect(28,129,1060,2,bronze);
     for(let i=0;i<12;i++){
       const x=43+i%3*360,y=158+Math.floor(i/3)*214;
       pair.tile(old,i,f%8,x,y,3);
       pair.tile(sheet,i,frame(i,f),x+165,y,3);
       pair.label(names[i].name,x+155,y+183,19);
     }
     pair.save('compare-'+f);
   }
 }
})().catch(error=>{console.error(error);process.exitCode=1;});
