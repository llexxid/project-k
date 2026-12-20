'use strict';
// Heraldry for persistent HUD and transient panels. Pixel-perfect 9-slice borders
// keep the enamel pins and bronze caps square at different aspect ratios.
const pixel=require('./pixel.cjs'),save=require('./encode.cjs');
const fs=require('node:fs'),assert=require('node:assert/strict'),{PNG}=require('pngjs');
process.chdir(require('node:path').dirname(__dirname));
fs.mkdirSync('deliver',{recursive:true});
const inks=['000000','1a1319','302026','432d29','69402d','996035','cc8f44','efbc65','ffeda6',
  '11243b','203f66','337eab','91dfe6','fff3d5','922430','eb4337'];
function emit(name,p,colors=inks) {
 const out=new PNG({width:p.w,height:p.h});
 const palette=colors.map(hex=>[...hex.match(/../g).map(s=>parseInt(s,16)),255]);
 p.b.forEach((v,i)=>{if(v)out.data.set(palette[v],i*4)});
 save('deliver/'+name+'.png',out);
}

{
 const book=pixel(),{poly,line,box,dot,outline}=book;
 // Codex in quarter view. Turned vellum leaves and a crimson ribbon extend below the spine.
 poly(9,5,36,11,11,17,8,43,15,38,43,35,44,8,40);
 line(11,6,34,7,38,10,40,35,44,38,43);line(10,36,43,39,29);
 poly(6,7,31,38,34,37,41,11,38,7,36);poly(13,7,32,37,35,36,39,10,36,7,35);
 line(7,11,35,36,38);line(8,13,37,29,39);
 poly(14,17,35,23,36,21,44,19,42,15,44);line(15,17,36,16,42);line(15,19,37,18,41);
 poly(1,5,34,10,7,14,4,43,9,38,37,9,33,6,35);
 poly(9,6,32,11,7,14,5,42,10,37,36,10,32);
 poly(10,8,31,12,7,15,5,42,10,39,23,18,29);line(11,11,8,14,5,41,10);
 line(9,15,6,10,32);line(11,16,6,11,32);
 line(6,18,8,39,12,35,33,14,30,18,8);
 line(8,18,8,33,11);line(5,15,30,27,32);line(7,15,29,19,9);
 for(let j=0;j<3;j++){
   const x=11-2*j,y=8+10*j;
   line(4,x,y,x+4,y-1,x+6,y);line(7,x,y-1,x+4,y-2,x+6,y-1);dot(x+1,y-1,8);
 }
 poly(5,34,8,43,9,41,18,38,12);
 line(8,34,8,43,9,41,17);line(7,37,9,40,12,41,16);
 poly(5,29,35,37,29,39,28,38,37);line(7,30,35,37,35,39,28);line(8,31,35,37,31);
 // Golden, flared wings flank the ascending sword of the army.
 poly(9,16,19,24,21,29,22,36,18,32,27,23,29,17,25);
 poly(7,17,17,25,21,25,27,20,25,19,23,23,24,18,20);
 poly(7,28,21,37,18,34,22,29,24,33,24,31,26,26,27);
 line(8,17,17,24,21);line(8,29,21,36,18);
 poly(4,23,25,26,15,28,13,29,17,26,27,24,30);
 poly(7,24,25,27,15,28,14,28,17,25,28);
 line(8,24,25,27,15);line(8,21,24,29,25);box(7,24,28,2,2);dot(25,25,13);
 outline(1,true);
 const ink=new Set([...book.b.keys()].filter(i=>book.b[i]));
 const queue=[ink.values().next().value];
 while(queue.length){
   const i=queue.pop();
   if(!ink.delete(i))continue;
   const x=i%48,y=Math.floor(i/48);
   assert(x>0&&x<47&&y>0&&y<47,'book edge');
   queue.push(i-1,i+1,i-48,i+48);
 }
 assert.equal(ink.size,0,'disconnected book pixels');
 emit('ExperienceBook',book);
}

// Build the upper-left quadrant once, mirroring the geometry at the other corners.
function quarters(p,draw) {
 for(const sx of [1,-1])for(const sy of [1,-1]){
   const at=(x,y,c)=>p.dot(sx<0?p.w-1-x:x,sy<0?p.h-1-y:y,c);
   draw(at,sy>0);
 }
}
{
 const frame=pixel(56);
 quarters(frame,(at,top)=>{
   for(let i=0;i<28;i++){
     [1,top?6:5,4,1].forEach((v,j)=>{at(i,j,v);at(j,i,v)});
   }
   for(let x=0;x<23;x++)for(let y=0;y<23;y++){
     const h=Math.min(x,y),d=x+y;
     if(h>5 && d>16)continue;
     const side=x>y?top:true;
     const edge=d===16||h===5&&d>16;
     const bevel=d===15||h===4&&d>15;
     if(d>20 && (h>4||d>23))continue;
     at(x,y,edge?1:bevel?4:d===0||h===0?1:h===1&&d<18?side?8:6:h===2?7:h===3?6:5);
   }
   for(let x=1;x<=11;x++)for(let y=1;y<=11;y++){
     const r=Math.abs(x-6)+Math.abs(y-6);
     if(r<=5)at(x,y,[12,top?11:10,10,9,top?7:6,3][r]);
   }
   at(6,top?5:7,13);
 });
 emit('ExpeditionFrame',frame);
}
{
 // One mahogany plank for the two HUD rails and the title strips.
 const plank=pixel(112,40),{box,line,dot}=plank;
 box(2,0,0,112,40);
 box(3,0,3,112,12);box(3,0,17,112,3);box(3,0,26,112,5);
 box(1,0,0,112,1);box(6,0,1,112,1);box(4,0,2,112,1);
 box(1,0,37,112,3);box(5,0,37,112,1);
 for(const s of [0,1]){
   const x=v=>s?111-v:v;
   line(2,x(0),9,x(15),9,x(18),7,x(37),7);
   line(2,x(6),11,x(21),11,x(27),10,x(42),10);
   line(3,x(9),34,x(30),34,x(34),33,x(48),33);
   line(2,x(16),29,x(22),29,x(25),28,x(30),28);
   line(4,x(0),4,x(9),4,x(13),3,x(38),3);
   line(4,x(0),36,x(17),36,x(21),35,x(29),35);
   for(let i=0;i<7;i++)dot(x(i),37,6);
 }
 emit('ExpeditionRail',plank);
}
{
 // Neutral cast bronze. The same relief takes gold, blue or disabled wood tint.
 const plate=pixel(42,26);
 quarters(plate,(at,top)=>{
   for(let x=0;x<21;x++)for(let y=0;y<13;y++){
     const d=Math.min(x,y),m=x+y;
     if(m<3)continue;
     const v=m===3?1:d===0?1:d===1||m===4?top?6:2:d===2?top?4:3:d===3?top?5:2:top?5:4;
     at(x,y,v);
   }
   at(4,4,2);at(4,5,2);at(5,4,2);at(4,4,6);
 });
 emit('ExpeditionPlate',plate,['000000','54494a','ae9491','d1b1a0','f3e7d9','fffaf1','ffffff']);
}
