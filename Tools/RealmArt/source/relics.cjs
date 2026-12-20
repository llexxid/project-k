'use strict';
// 48-pixel item sheets. Index zero is clear. Every silhouette is authored once.
// Metals share their ramps with the kingdom inventory. Spare inks describe the material.
const pixel = require('./pixel.cjs'), save = require('./encode.cjs');
const { PNG } = require('pngjs'), fs = require('node:fs'), assert = require('node:assert/strict');
process.chdir(require('node:path').dirname(__dirname));
const trim = ['000000','2c2226','784027','c47b31','f2bd5c','fff2bd','46596e','839fb5','d9eaed','203f66','337eab','91dfe6'];
const ramps = {
 obsidian:['413660','62568d','bda7f3','17152a'],
 shard:['000000','15191e','20262c','304154','404d54','58676a','617d97','a8c5d5','ebf9ff','56221d','833424','cc5a32','ed641d','ff8820','ffda64','fff6b6'],
 silk:['862637','da4032','ff8953','55add0'],
 ruby:['862637','da4032','ff8953','4a2432'],
 jade:['195354','3da18a','a6e4cb','192f42'],
 hide:['55242a','89362a','c05c32','f09b54'],
 flame:['983125','eb552b','ffad47','59293a'],
 dusk:['4f386f','9561c7','eabfff','211e39'],
 paper:['a96634','d79b55','ffe09a','932b22'],
 brick:['1e1b24','302d36','46434b','626169','83838a','a3a5ac','c6c6c5','d51f22','f62f24','ff583a','ff9265','842028','4a1c24','b31b21']
};
const names = ['선왕의 검집','그을린 벽돌','용이빨','선봉기','깨진 수정구','순은 경종','금빛 저울','잉크병','귀환 나침반','낡은 지도','청동 방패','경비대 나팔','흑요석 곡괭이','낡은 광차','잿빛 왕관의 파편','시간의 티끌'];
const palettes = ['hide','brick','flame','silk','dusk','jade','ruby','jade','ruby','paper','jade','hide','obsidian','ruby','shard','ruby'];
const watch=names.length-1;
const round = Math.round;
const P = (id,f) => {
 const p = pixel(), { b, dot, box, oval, line, outline } = p;
 const colors = id === 14 ? ramps.shard : id === 1 ? [trim[0], ...ramps.brick] : trim.concat(ramps[palettes[id]]);
 const palette = colors.map(v=>v.match(/../g).map(k=>parseInt(k,16)));
 // Bias circles by a fraction of a pixel to keep their four poles flat at icon sizes.
 const disc = (c,x,y,r) => oval(c,x,y,r+.39,r+.39);
 const lozenge = (c,x,y,w,h=w) => poly(c,x,y-h,x+w,y,x,y+h,x-w,y);
 const stud = (x,y,ink=4) => {
   box(1,x-1,y-1,3,3);box(ink,x-1,y-1,2,2);dot(x-1,y-1,5);
 };
 // Restrict highlights to existing facets, never a detached effect.
 function sheen(ramp,phase=0,tilt=.45,period=48,span=8) {
   for(let i=0;i<b.length;i++) {
     const levels=ramp[b[i]];
     if(!levels) continue;
     const x=i%48, y=Math.floor(i/48);
     const d=Math.abs(((x+y*tilt-(f+phase)*period/8+period*4.5)%period)-period/2);
     if(d<span) b[i]=levels[d<span*.38?1:0];
   }
 }
 // Reject zero-length edges and non-adjacent edge crossings before rasterization.
 function poly(c,...points) {
   const n=points.length/2;
   const xy=i=>[points[2*(i%n)],points[2*(i%n)+1]];
   const area=([x,y],[u,v],[s,t])=>(u-x)*(t-y)-(v-y)*(s-x);
   const fail=()=>id+' frame '+f+' polygon '+points.join(',');
   assert(n>=3 && Number.isInteger(n) && points.every(Number.isFinite), fail());
   for(let i=0;i<n;i++) {
     const a=xy(i),e=xy(i+1);
     assert(a[0]!==e[0]||a[1]!==e[1],fail());
     for(let j=i+2;j<n;j++) {
       if(i===0&&j===n-1) continue;
       const u=xy(j),v=xy(j+1);
       if([0,1].some(k=>Math.max(a[k],e[k])<Math.min(u[k],v[k]) || Math.min(a[k],e[k])>Math.max(u[k],v[k]))) continue;
       if(area(a,e,u)*area(a,e,v)<=0 && area(u,v,a)*area(u,v,e)<=0) throw Error(fail());
     }
   }
   p.poly(c,...points);
 }

 // An empty sword sheath. Flat gilt chape, royal blue leather and a knotted sash.
 if(id===0){
   // Side view with the chape tapered to match the tip of the blade
   poly(1,3,41,36,5,42,11,7,44,3,44);
   poly(9,4,41,36,6,41,11,7,43,4,43);
   poly(10,5,40,36,7,38,9,7,41);
   line(3,9,40,35,14);
   line(11,9,37,30,15);
   poly(2,3,40,8,34,9,37,13,39,7,44,4,44,3,43);
   poly(3,3,40,7,36,8,39,11,39,6,43,4,43,3,42);
   line(4,3,40,7,36,8,39,11,39,8,41);
   line(5,4,40,7,37);
   line(1,8,34,9,37,11,39,13,39);line(4,9,34,10,37,12,38);
   line(9,5,41,7,39,8,40,6,42);
   dot(4,42,5);
   poly(2,33,8,37,4,43,10,39,14,39,11,36,8);
   line(3,34,8,37,5,42,10,40,12);
   line(4,34,8,37,5,42,10);
   line(5,37,4,41,8);line(1,33,10,37,14);
   line(4,32,10,32,13,34,15,37,15);dot(33,13,5);dot(34,12,14);
   // Wrapped suspension belts and a short trailing tie
   poly(12,32,21,37,21,41,24,42,29,38,27,36,28,36,24,32,23);
   line(14,33,22,37,22,40,24,41,27);
   poly(12,30,22,34,23,34,26,31,32,27,33,27,31,25,31,30,26);
   line(13,31,23,33,24,33,26,30,31,28,32);
   line(14,31,23,32,25,29,30,27,30);
   line(1,23,18,29,24);line(13,24,17,30,23);line(14,25,16,31,22);
   line(12,26,15,32,21);line(4,26,14,33,21);
   line(15,25,16,27,18);lozenge(1,32,21,3);lozenge(4,32,21,2);dot(32,20,5);
   line(3,14,28,19,33);line(4,15,27,20,32);line(5,15,27,16,28);
   sheen({3:[3,4],4:[4,5],10:[10,11]},2,-.64,64,7);
 }

 // Stone and char use a cool grey ramp. Only the cracks carry heat.
 if(id===1){
   poly(1,4,17,26,6,29,6,43,13,44,16,44,28,42,30,39,30,37,33,20,41,17,41,4,34,3,31,3,20);
   // Fractured end and long face
   poly(3,4,19,19,26,19,40,6,34,4,31);
   poly(4,5,21,17,27,17,36,14,36,5,31);
   poly(4,20,26,43,15,43,27,39,29,36,32,21,39);
   poly(5,21,26,42,16,42,21,38,23,37,26,32,27,29,31,21,34);
   line(3,20,38,27,35,30,35,35,32);
   line(6,20,27,20,33);line(6,32,22,37,20);
   line(3,39,25,42,24);line(4,33,25,35,24);
   // Bevel and freshly exposed stone
   poly(6,4,18,26,7,29,7,42,13,43,15,20,26,16,25);
   poly(5,10,18,24,11,30,11,35,14,35,16,24,21,22,21,20,23,17,23);
   line(7,5,18,26,7,29,7,36,10);line(7,4,19,18,26,20,26,42,15);
   line(5,12,18,17,16,21,16);line(6,10,18,13,19,19,18);
   line(7,17,20,20,19);line(5,31,18,35,16);
   line(5,13,26,17,28);line(3,12,32,16,34,17,37);
   // Soot collects along two chipped corners and thins towards the centre.
   poly(4,13,13,26,7,29,7,42,13,41,15,36,16,32,15,28,17,24,16,25,14,19,15,19,13);
   poly(3,16,12,26,7,29,7,41,13,36,14,31,13,28,15,24,13,20,13);
   poly(2,20,10,26,7,29,7,38,12,33,13,28,11,25,12);
   line(1,25,9,28,8,33,11);line(2,34,14,38,14);
   poly(2,4,20,8,22,9,25,13,28,11,31,13,35,6,32,4,30);
   poly(3,5,22,8,24,8,26,11,29,9,29,6,27);
   line(1,5,28,8,30,9,32);line(5,14,27,17,29);
   poly(2,36,32,38,27,43,22,43,27,39,29);
   line(3,40,26,42,24);line(3,30,33,34,31);
   const heat=[14,8,9,10,11,10,9,8];
   const fissure=(delay,...path)=>{
     for(const [dx,dy] of [[1,0],[0,1],[-1,0],[0,-1]])
       line(13,...path.map((v,k)=>v+(k%2?dy:dx)));
     line(heat[(f+8-delay)%8],...path);
   };
   fissure(0,22,10,23,14,19,17,25,18,24,21,29,22);
   fissure(2,29,22,27,27,30,29,28,34);
   fissure(4,27,27,24,28,23,30);
   fissure(5,29,22,33,17,37,16);
   fissure(3,19,17,15,16,11,20,9,20);
   for(const [x,y,t] of [[29,22,2],[27,27,3],[19,17,1]])
     dot(x,y,heat[(f+8-t)%8]);
 }

 // Ivory fang, brass mounting and a live ember travelling through a forked crack.
 if(id===2){
   poly(2,22,8,28,3,34,3,38,7,38,14,29,16,23,12);
   poly(4,23,8,28,3,34,3,37,7,35,7,32,5,28,6,25,10);
   poly(1,27,10,29,6,33,6,36,9,36,12,30,13);line(3,25,9,28,5,34,5,36,8);line(5,26,6,29,4,32,4);
   poly(1,14,8,21,6,34,10,40,16,39,24,34,32,26,38,17,42,5,44,10,40,16,34,20,26,20,20,16,16);
   poly(7,15,9,21,7,33,11,39,17,38,24,33,32,26,37,17,41,8,43,16,35,21,26,21,20);
   poly(8,16,11,20,8,31,12,36,17,34,24,30,31,21,38,10,42,17,35,22,26,21,20);
   poly(5,21,15,28,17,28,24,24,31,18,36,22,28,23,21);
   line(5,9,42,16,38,22,33);line(6,35,28,32,32,28,34);
   poly(1,14,11,20,9,35,13,41,19,39,24,31,19,20,16,15,16);
   poly(2,15,12,20,10,34,14,40,19,39,23,32,18,20,15,16,15);
   line(4,16,13,20,11,33,15,39,19);line(3,17,14,20,12,34,16);
   lozenge(1,28,15,5,6);lozenge(4,28,15,4,5);lozenge(12,28,15,3,4);lozenge(13,28,14,2);dot(27,13,5);
   line(2,31,19,32,23,28,26,29,29,22,35);
   line(2,32,23,35,24,34,26);
   const glow=[12,12,13,14,5,14,13,12];
   line(glow[f],30,18,31,23,27,26);
   line(glow[(f+6)%8],27,26,28,29,22,34);
   line(glow[(f+5)%8],31,23,34,24,33,26);
   lozenge(glow[(f+1)%8],28,15,1);
   sheen({7:[7,8],8:[8,5]},3,-.25,34,6);

 }
 // A travelling fold lifts the free edge. The crest and hems share its cloth coordinates.
 if(id===3){
   poly(9,15,14,20,17,23,11,27,17,32,14,29,25,17,25);
   poly(4,16,15,20,19,23,12,26,19,31,15,28,23,18,23);
   line(5,16,15,19,19);line(5,20,18,23,12);line(5,27,18,30,16);
   line(3,18,23,28,23);line(4,18,24,28,24);
   lozenge(12,23,21,2);lozenge(13,23,21,1);dot(23,20,14);
   const crest=b.slice();
   b.fill(0);
   poly(2,8,11,12,11,12,42,10,44,8,43);line(4,9,11,9,42);line(3,10,11,10,43);
   lozenge(2,10,7,4,5);lozenge(4,10,6,3,4);line(5,9,5,10,3);poly(3,10,7,13,6,10,10);
   box(2,7,11,7,3);box(4,7,11,6,1);
   const edge=43-round(1.5*Math.sin(f*Math.PI/4));
   for(let x=12;x<=edge;x++) {
     const u=(x-12)/32;
     const phase=Math.PI*2*(u-f/8);
     const rise=round(1-1.3*Math.sin(u*Math.PI*1.4)+4*u*u*Math.sin(phase));
     const light=Math.cos(phase);
     const cut=round((edge-x)*1.4);
     for(let y=10;y<=30;y++){
       const dy=Math.min(y-10,30-y);
       if(dy>cut) continue;
       const shade=Math.cos(phase+(y-20)*.035);
       const fold=x<15||shade<-.80?9:shade>.93?15:10;
       let ink=crest[48*y+x]||fold;
       if(ink===5&&light<-.6)ink=4;
       if(!dy) ink=x>14&&light<-.45?3:4;
       else if(dy===cut) ink=9;
       dot(x,y+rise,ink);
     }
   }
   for(const y of [14,26]){box(2,9,y,6,3);box(4,9,y,6,1);dot(10,y,5)}
 }

 // The chipped rim stays still. A violet glint divides at each fork.
 if(id===4){
   oval(1,23,40,15,3);oval(2,23,39,14,3);oval(4,23,38,13,2);box(3,17,32,13,7);box(2,24,33,6,6);box(5,18,35,2,4);
   disc(15,23,21,16);
   disc(12,23,21,15);
   poly(13,9,18,12,12,18,8,26,7,33,12,35,19,29,18,24,24,18,26,12,24);
   poly(14,10,18,14,11,21,7,25,8,19,10,16,15,15,20,12,22);
   line(5,12,16,16,11,21,9);box(5,12,17,2,2);dot(19,13,5);
   line(13,12,28,16,31,21,32);line(13,34,24,31,28,27,30);
   poly(0,27,4,29,13,35,14,43,10,39,3);
   line(15,27,6,28,13,35,15,37,14);
   poly(13,28,10,32,13,35,12,36,14,30,14);line(14,28,9,29,12,33,13);
   line(15,28,13,22,18,25,23,19,28,21,32);line(15,22,18,17,17,15,20);
   line(15,25,23,30,21,35,25,38,25);
   const seam=[12,13,14,5,14,13,13,12];
   line(seam[(f+1)%8],21,17,17,16,15,19);
   line(seam[f],27,13,21,18,24,23);
   line(seam[(f+6)%8],24,23,18,28,20,32);
   line(seam[(f+5)%8],25,22,30,20,35,24,38,24);
   poly(2,6,26,14,30,23,33,32,30,40,25,36,33,30,36,16,36,10,33);
   line(4,6,26,13,31,22,33,32,31,39,26);line(3,9,30,16,34,29,35,37,31);
   lozenge(1,23,34,4);lozenge(4,23,34,3);lozenge(12,23,34,2);dot(22,33,5);
   sheen({12:[12,13],13:[13,14],14:[14,5]},3,.64,37,6);
 }
 // Bell: the silver casting stays suspended. The clapper swings inside the lip.
 if(id===5){
   oval(2,23,9,5,6);oval(4,22,8,4,5);oval(0,23,8,3,3);line(5,19,7,21,4,23,4);
   const o=23;
   poly(6,17,11,29,11,34,16,35,22,36,28,41,34,39,37,9,37,6,34,11,28,12,19,14,15);
   poly(7,17,12,28,12,32,17,32,27,37,33,8,34,13,26,14,17);
   poly(8,17,12,24,12,27,17,25,25,28,32,10,34,15,25,15,17);
   poly(5,17,16,20,14,18,20,18,26,14,31,16,24);
   line(8,31,17,32,21,32,26,35,31);
   box(2,18,10,11,3);box(4,18,10,9,2);box(5,19,10,3,1);
   line(6,13,27,21,25,34,27);
   line(6,12,29,21,27,35,29);line(8,13,28,21,26,34,28);
   lozenge(6,22,26,4,5);lozenge(2,22,26,3,4);lozenge(4,22,26,2,3);lozenge(10,22,26,1,2);
   sheen({7:[7,8],8:[8,5]},4,.2,36,5);
   oval(6,o,36,18.3,6.4);oval(8,o,35,18.3,6.4);
   oval(1,o,36,16.4,4.3);line(7,10,39,15,41,30,41,36,39);
   // Suspended from the shoulder. The ball rises two pixels at either end of its arc.
   const angle=.48*Math.sin(f*Math.PI/4);
   const x=o+round(16*Math.sin(angle)),y=21+round(16*Math.cos(angle));
   const neck=o+round(9*Math.sin(angle));
   disc(1,x,y,5);
   line(2,neck,31,x,y);line(4,neck-1,31,x-1,y);
   disc(2,x,y,4);disc(3,x,y-1,3);disc(4,x-1,y-1,2);
   box(5,x-2,y-3,2,2);line(3,x,y+3,x+2,y+2);
   // The clapper recedes behind the silver lip at either end of the swing.
   line(8,10,32,15,30,31,30,36,32);line(6,10,33,15,31,31,31,36,33);
 }

 // A trail of warm light crosses the scales and pivot.
 if(id===6){
   oval(2,23,41,11,2);oval(3,23,40,10,2);oval(4,23,39,8,1);
   poly(2,20,16,26,16,26,34,30,39,16,39,20,34);box(3,20,16,4,19);box(4,21,16,2,18);
   line(4,21,34,18,38);line(5,21,20,21,27);box(2,18,31,11,4);box(4,19,31,8,1);
   lozenge(2,23,8,4,6);lozenge(4,23,8,3,5);lozenge(5,22,7,1,3);
   for(let s of [-1,1]){
    let x=23+13*s,y=14;
    line(2,x,y,x-7,y+13);line(2,x,y,x+7,y+13);
    line(4,x,y,x-6,y+13);line(4,x+1,y+1,x+6,y+13);
    poly(2,x-8,y+13,x+8,y+13,x+5,y+18,x+2,y+20,x-2,y+20,x-6,y+18);
    poly(3,x-7,y+13,x+7,y+13,x+4,y+17,x,y+19,x-5,y+17);
    line(4,x-6,y+14,x-4,y+17,x,y+18);
    oval(4,x,y+13,8,2);oval(2,x,y+13,6,1);line(5,x-6,y+12,x-3,y+12);
    poly(2,23,10,23+11*s,y-4,x,y-2,x,y+2,23,16);
    line(3,23,11,23+11*s,y-3,x,y+1);line(4,23,11,23+10*s,y-3);
    lozenge(2,x,y,3);lozenge(4,x,y-1,2);dot(x-1,y-1,5)
   }
   lozenge(1,23,14,5,6);lozenge(3,23,14,4,5);lozenge(4,23,13,3,4);lozenge(13,23,14,2,3);dot(22,13,5);

   sheen({3:[3,4],4:[4,5],13:[13,14]},.5,.35,42,6);
 }
 // Light through ink, writing quill and the ripple of a drop inside the glass.
 if(id===7){
   poly(6,11,21,27,21,28,25,33,29,32,40,28,43,9,43,5,39,6,29,11,25);
   poly(7,12,22,26,22,27,26,31,30,30,39,27,41,10,41,7,38,7,30,12,26);
   poly(9,8,30,12,27,26,27,30,31,29,39,26,40,11,40,8,38);
   poly(10,9,30,13,27,24,27,29,30,20,29,13,30,11,38,9,37);
   line(11,9,32,9,30,13,28);line(11,13,39,20,39);line(8,27,40,30,38,30,34);
   line(5,8,29,12,26);box(5,8,32,2,3);
   oval(2,19,22,11,4);oval(3,19,21,11,4);oval(4,19,20,11,3);oval(15,19,20,9,2);line(5,10,21,14,22,18,22);
   lozenge(2,19,34,6,5);lozenge(4,19,33,5,4);lozenge(9,19,33,3);
   line(2,17,20,37,5);line(4,18,20,38,5);
   poly(1,23,15,25,9,31,6,30,9,36,4,43,3,40,11,37,14,33,14,35,15,29,18,23,18);
   poly(8,24,15,26,10,29,8,28,11,36,5,42,4,39,10,36,13,31,14,33,15,29,17,24,17);
   poly(7,24,16,40,6,38,11,33,13,35,10,29,16);
   line(5,26,11,29,9);line(5,30,11,36,6,41,4);line(6,23,17,33,10,40,6);
   line(6,29,9,28,12);line(6,38,11,34,12);line(7,34,7,33,9);
   line(10,13,38,16,39,21,39);line(11,13,39,15,39);

   const reflected=[9,10,11,14,11,10,9,9];
   for(let k=0;k<5;k++){
     const color=reflected[(f+8-k)%8];
     line(color,14-k,30,15-k,29);line(color,22+k,29,23+k,30);
   }
   lozenge(reflected[(f+6)%8],19,33,2);
   sheen({7:[7,8],8:[8,5]},3,-.4,48,7);
 }
 // The homing needle overshoots north-east, then settles.
 if(id===8){
   oval(2,24,8,6);oval(4,23,7,5);oval(0,24,7,3);line(5,19,6,21,3,24,3);
   box(2,20,10,9,4);box(3,21,10,5,3);
   oval(2,23,27,18,17);oval(3,23,25,18,17);oval(4,22,24,17,16);disc(3,23,25,15);disc(1,23,25,14);
   disc(9,23,25,13);
   line(5,7,22,9,17,13,13,17,11);line(2,36,32,32,36,28,38);
   for(let a=0;a<8;a++){
    let u=Math.PI*a/4,dx=Math.cos(u),dy=Math.sin(u),len=a%2?10:13;
    line(10,round(23+dx*len),round(25+dy*len),round(23+dx*6),round(25+dy*6));
    if(!(a%2)){
      lozenge(10,round(23+dx*8),round(25+dy*8),2);
      lozenge(4,round(23+dx*13),round(25+dy*13),1);
      line(11,round(23+dx*11),round(25+dy*11),round(23+dx*8),round(25+dy*8));
    }
   }
   const angle=[-54,-36,-25,-32,-43,-52,-61,-59][f]*Math.PI/180;
   for(const sign of [-1,1]){
    const x=23+round(12*Math.cos(angle)*sign),y=25+round(12*Math.sin(angle)*sign);
    const vx=round(3*Math.cos(angle+Math.PI/2)),vy=round(3*Math.sin(angle+Math.PI/2));
    poly(sign===1?12:6,x,y,23+vx,25+vy,23-vx,25-vy);
    poly(sign===1?13:8,x,y,23,25,23-vx,25-vy);
    line(sign===1?14:5,x,y,23-vx,25-vy)
   }
   disc(1,23,25,3);disc(3,23,25,2);box(4,22,24,2,2);dot(22,24,5);

 }
 // A runner traces the route. Folds are on the parchment, not over the ink.
 if(id===9){
   poly(2,4,12,16,6,28,10,40,5,43,15,41,19,43,21,44,36,31,41,17,37,6,43,5,32,7,29,5,27);
   poly(13,5,13,16,7,28,11,39,6,42,15,40,19,42,21,43,35,31,40,17,36,7,42,6,32,8,29,6,27);
   poly(14,5,13,15,8,16,35,7,41,6,32,8,29,6,27);
   poly(14,28,11,39,6,42,15,40,19,42,21,43,35,31,40);
   line(12,16,8,18,36);line(5,17,8,19,35);
   line(12,27,11,30,39);line(5,28,11,31,39);
   line(5,6,13,15,8);line(5,29,11,38,7);line(12,8,39,14,36);line(12,32,38,41,34);
   poly(2,8,21,11,14,15,19);poly(12,8,21,11,14,12,19);line(5,10,16,11,14,12,16);
   poly(2,18,21,22,15,26,22);poly(12,18,21,22,15,22,20);
   // A blue estuary and two mountain ranges give the folds a readable scale.
   poly(10,33,36,36,31,35,28,38,24,39,27,38,30,41,34);
   line(11,34,35,37,31,36,28,38,25);line(5,20,18,22,15,23,17);
   line(12,9,23,12,22,14,23);line(12,20,33,22,32,26,33);
   line(12,30,13,35,10,38,10);
   line(15,32,14,38,20);line(15,33,14,39,20);line(15,38,14,32,20);line(15,39,14,33,20);
   const path=[[10,34],[11,30],[13,27],[17,25],[21,26],[24,28],[27,25],[31,21]];
   for(const [x,y] of path)box(2,x,y,2,2);
   lozenge(9,10,34,3);lozenge(10,10,34,1);
   // Move a brief reflection across each dash while preserving the route.
   for(let k=0;k<path.length;k++){
     const phase=(f+8-k)%8,[x,y]=path[k];
     if(phase===0){lozenge(9,x,y,2);lozenge(11,x,y,1);dot(x,y,5)}
     if(phase===1){box(10,x,y,2,2);dot(x,y,11)}
   }
 }
 // Mirrored bronze flanges, hammered boss and a scalloped enamel field.
 if(id===10){
   poly(2,4,10,14,9,23,4,32,9,42,10,41,23,38,30,32,37,23,44,14,37,8,30,5,23);
   poly(3,4,10,14,9,23,4,32,9,42,10,40,23,36,30,31,36,23,42,15,36,10,30,6,23);
   poly(4,4,10,14,9,23,4,32,9,42,10,39,13,31,12,23,8,15,12,8,13,9,23,14,31,22,40,14,34,8,26);
   line(5,5,10,14,9,23,4);line(4,39,14,38,22,34,30,28,36);
   poly(2,8,13,15,12,23,8,31,12,38,13,37,23,32,31,23,39,14,31,9,23);
   poly(12,10,15,17,14,23,11,29,14,36,15,35,23,31,29,23,36,15,29,11,23);
   poly(13,10,15,17,14,23,11,23,36,15,29,11,23);
   line(14,11,15,17,14,22,12);line(13,33,23,31,27,26,32);
   for(const s of [-1,1]){
     const x=d=>23+s*d;
     poly(2,x(2),22,x(11),17,x(10),22,x(8),23,x(8),25,x(3),29);
     poly(3,x(3),22,x(11),17,x(10),20,x(4),25);
     line(4,x(3),21,x(11),17);line(4,x(4),25,x(8),23);
   }
   poly(2,20,13,23,10,26,13,25,30,23,35,21,30);
   box(4,21,13,2,17);box(3,23,12,2,19);
   disc(1,23,22,6);disc(4,23,22,5);disc(2,24,23,4);disc(3,23,22,4);
   disc(4,22,21,3);line(5,20,21,22,19,23,19);
   for(const [x,y] of [[7,12],[23,7],[39,12],[37,25],[31,34],[23,40],[15,34],[9,25]])stud(x,y,3);
   sheen({3:[3,4],4:[4,5],12:[12,13],13:[13,14]},2,.52,41,6);
 }
 // A hollow horn, with a hanging leather cord and rolled gold and horn reflecting light.
 if(id===11){
   line(1,12,30,13,40,20,44,28,43,33,38,35,26);
   line(12,13,30,14,39,20,43,28,42,32,38,34,26);
   line(14,13,30,15,38,20,42,28,41,31,37,33,26);
   poly(7,4,34,10,31,16,28,22,22,25,13,34,14,40,23,34,30,25,34,14,36,6,36);
   poly(8,5,34,11,31,17,28,23,22,26,13,34,14,37,23,29,30,21,33,13,35);
   poly(5,10,32,17,28,23,20,27,14,30,19,25,26,19,30);
   poly(2,16,27,21,24,24,34,19,36);line(3,17,27,20,35);line(4,18,26,21,34);
   poly(2,23,18,26,15,37,26,33,30,30,27);line(4,24,18,33,28);
   poly(2,4,33,9,30,11,36,5,38);line(4,5,33,8,32);line(3,9,32,10,36);
   poly(1,23,10,25,6,31,7,36,10,41,16,43,23,40,27,34,26,28,22,24,16);
   poly(3,24,10,26,7,31,8,36,11,40,16,42,23,40,26,34,25,29,21,25,16);
   poly(4,24,9,26,7,31,8,36,11,40,16,41,21,33,14);
   poly(2,27,10,29,9,34,11,39,17,40,23,37,24,32,21,28,16);
   poly(1,28,11,31,11,35,14,38,19,38,22,35,21,30,17);
   poly(12,29,11,32,12,35,15,37,19,33,15,29,14);line(5,26,7,31,8,35,11);line(3,17,40,20,42,26,41);line(4,16,39,18,40);
   lozenge(3,22,30,3,4);lozenge(11,22,30,1,2);

   sheen({3:[3,4],4:[4,5],7:[7,8],8:[8,5],12:[12,13]},0,-.55,52,10);
 }
 // Volcanic glass. A narrow band of light glides across two continuous knapped edges.
 if(id===12){
   // Dark hardwood haft, diagonal leather grip and two brass ferrules.
   poly(1,4,39,34,9,39,14,9,44,5,44,3,42);
   poly(2,5,39,34,10,38,14,9,43,5,43);
   poly(3,5,39,33,11,35,13,6,42);
   line(4,5,40,31,14);line(1,17,33,28,22);
   poly(1,4,38,14,28,20,34,10,44,6,44,4,42);
   poly(2,5,38,14,29,19,34,9,44,5,41);
   for(let j=0;j<3;j++){
     let x=6+j*3,y=37-j*3;
     line(1,x,y,x+6,y+3);line(3,x+1,y-1,x+4,y+1);line(4,x+1,y-1,x+2,y);
   }
   line(3,4,39,9,44);line(4,4,39,7,42);line(5,4,39,5,40);
   line(1,14,28,20,34);line(4,15,27,21,33);line(5,15,27,18,30);
   poly(2,23,19,30,13,35,18,29,25);line(4,23,19,29,25);line(5,23,19,26,22);
   poly(2,31,10,35,6,41,12,37,16);line(4,32,10,35,7,40,12);line(5,34,8,35,7,37,9);
   // Tapered obsidian points meet beneath a four-sided bronze eye.
   poly(15,4,4,15,3,23,5,29,8,37,16,42,23,44,31,43,42,39,32,35,26,28,20,22,14,14,9);
   poly(12,4,4,15,3,23,5,29,8,24,14,14,8);
   poly(13,4,4,15,3,22,5,25,7,17,6,14,7);
   poly(12,37,16,42,23,44,31,43,42,40,28,34,21);
   poly(13,38,19,42,24,44,31,43,40,42,31);
   poly(12,36,25,39,28,41,34);poly(12,16,8,23,11,22,13);
   line(14,4,4,14,3,21,5);line(13,21,5,27,8);line(14,40,21,43,27,44,32);
   line(13,14,9,21,13);line(13,35,25,39,31);
   sheen({12:[12,13],13:[13,14],14:[14,8]},.5,.5,60,9);
   poly(1,22,14,30,6,39,15,31,23);
   poly(3,23,14,30,7,38,15,31,22);poly(4,23,14,30,7,34,11,27,18);
   line(5,23,14,30,7,33,10);line(2,28,19,31,22,37,16);
   lozenge(1,30,14,5);lozenge(9,30,14,4);lozenge(10,30,13,3);lozenge(11,29,13,1);dot(29,12,8);
   sheen({9:[9,10],10:[10,11],11:[11,8]},.5,.5,60,7);
 }

 // A worn, iron-strapped ore tub. Reflections progress along a load of rubies.
 if(id===13){
   const gem=(x,y,w,h,t)=>{
     const flash=[13,13,14,14,5,14,13,13][(f+8-t)%8];
     poly(15,x-w,y,x-2,y-h,x+2,y-h,x+w,y,x+w-2,y+5,x-3,y+6);
     poly(12,x-w+1,y,x-2,y-h+1,x+2,y-h+1,x+w-1,y,x+1,y+5,x-2,y+5);
     poly(13,x-w+1,y,x-2,y-h+1,x+1,y-h+1,x+2,y,x-1,y+4);
     line(flash===5?14:flash,x-w+1,y,x-2,y-h+1,x+1,y-h+1);
     line(14,x-2,y-h+2,x-3,y);line(13,x+3,y,x+w-1,y);
     if(flash===5){line(5,x-2,y-h+1,x-2,y-h+3);line(5,x-3,y-h+2,x-1,y-h+2)}
   };
   box(1,5,15,38,11);
   gem(15,13,7,5,1);gem(31,13,7,6,5);gem(23,10,7,6,3);
   gem(10,17,6,5,0);gem(21,17,8,5,2);gem(34,17,8,5,6);
   // Heavy boards, weathered near the lower corners.
   poly(1,3,17,44,17,39,34,8,34);
   poly(2,4,18,43,18,39,32,8,32);poly(3,6,19,40,19,37,29,10,29);
   line(4,10,20,25,20);line(2,12,22,18,22,20,21);
   line(1,6,24,41,24);line(4,14,25,30,25);line(2,22,28,24,27,32,27);
   line(2,29,21,26,23);line(2,15,25,17,27,14,27,16,29);
   box(1,6,30,36,5);box(6,7,31,34,2);line(7,7,31,33,31);
   for(let s of [-1,1]){
     const x=d=>s<0?d:47-d;
     poly(1,x(6),18,x(12),18,x(16),31,x(10),31);
     poly(6,x(7),19,x(11),19,x(14),30,x(11),30);
     line(7,x(7),19,x(10),29);line(8,x(7),19,x(8),22);
     stud(x(10),22,3);stud(x(12),28,3);
   }
   box(1,2,15,43,5);box(6,2,16,43,3);line(7,2,16,44,16);line(8,3,16,17,16);line(7,20,17,35,17);
   for(let x of [13,34]){
     disc(1,x,37,7);disc(6,x,37,6);disc(7,x,36,5);
     disc(1,x,37,4);disc(6,x,38,3);
     line(8,x-5,35,x-3,32,x,31);line(6,x+3,34,x+5,36);
     disc(2,x,37,2);box(3,x-1,36,3,2);box(4,x-1,36,2,1);
   }
 }

 // The surviving tooth holds the same ember and pewter bevel as the dragon's crown.
 if(id===14){
   // Torn band, a broken spur on either side and the long blade of the crest.
   poly(2,5,17,12,21,15,28,19,25,22,16,21,8,25,2,30,11,29,21,32,24,37,19,42,19,39,24,41,26,36,30,40,34,34,36,34,39,29,38,26,43,19,42,16,40,10,42,11,38,6,35,10,31,8,28);
   poly(6,5,17,11,21,14,28,10,27);line(8,5,17,10,27);
   poly(6,31,25,37,20,41,19,37,24,38,26,34,29);
   line(8,32,24,37,19,42,19);line(7,37,23,37,20);
   poly(6,14,29,19,25,22,16,21,8,25,2,30,11,28,21,32,25,30,30);
   poly(7,16,28,20,24,23,16,21,8,25,2,26,13,24,21,20,28);
   poly(8,21,8,25,2,24,12,23,16);line(8,16,28,21,22,23,16);
   poly(3,28,10,30,12,28,21,32,25,25,23);
   line(7,28,20,29,23,32,25);line(3,23,17,25,17,24,19,26,21);
   poly(3,9,28,19,30,34,29,39,26,37,30,40,34,34,36,34,39,29,38,26,43,19,42,16,39,10,42,12,38,7,35,11,32);
   line(6,9,28,16,30,31,30,39,27);line(7,9,28,16,29,31,29,39,26);line(8,9,28,16,29,20,29);
   line(7,11,38,18,40,29,39,34,37);line(6,11,39,18,41,28,40);
   line(7,7,35,11,32,10,30);line(7,34,36,39,34,37,32);line(8,34,36,37,35);
   for(const x of [13,33]){
     lozenge(1,x,34,3);lozenge(6,x,34,2);line(8,x-1,34,x,32)
   }
   // Raised socket casts a shadow to the right. Heat travels down the fractured bezel.
   lozenge(1,24,32,10,11);lozenge(7,23,31,9,10);lozenge(6,24,32,8,9);
   line(8,14,31,23,21,27,25);line(7,30,33,23,41);
   lozenge(1,23,31,7,8);lozenge(10,23,31,5,6);
   const ember=[10,11,12,13,14,13,12,11];
   poly(ember[f],19,31,23,26,26,31,22,36);
   poly(ember[(f+7)%8],22,34,26,30,27,31,23,36);
   line(ember[(f+6)%8],27,32,29,34,27,38,29,40);
   line(ember[(f+4)%8],28,36,30,37,33,36);
   line(14,20,31,23,27);line(15,21,29,22,28);
   line(10,24,32,25,31);
 }
 // Pocket watch. The case, face and winder are static, with one full turn per strip.
 if(id===watch){
   const cx=23, cy=27;
   // The bow surrounds a fluted winding crown, connected to the case by a stem.
   poly(3,15,10,13,7,14,4,18,2,28,2,32,4,33,7,31,10,28,11,18,11);
   line(4,14,7,15,4,18,3,29,3,32,5);line(5,16,4,18,3,24,3);
   poly(1,16,7,18,4,28,4,30,6,30,8,28,10,18,10);
   box(2,20,8,7,4);box(4,21,8,2,4);
   box(1,18,5,11,5);box(3,19,5,9,4);box(4,19,5,9,1);
   for(let x=20;x<28;x+=2)line(2,x,6,x,8);
   box(5,20,5,3,1);
   disc(2,cx,cy,18);disc(3,cx,cy-1,18);disc(4,cx-1,cy-2,17);
   disc(5,cx,cy-1,16);disc(2,cx,cy,16);
   disc(3,cx,cy,15);disc(1,cx,cy,14);disc(4,cx,cy,13);
   disc(5,cx,cy+1,12);
   line(5,7,21,10,16,15,12,19,11);line(4,30,42,35,39,39,34);
   line(2,6,31,8,35);line(2,37,17,39,21);
   const radial=(a,r)=>[cx+round(r*Math.sin(a)),cy-round(r*Math.cos(a))];
   for(let i=0;i<12;i++){
     const a=i*Math.PI/6;
     line(i%3?2:1,...radial(a,12),...radial(a,i%3?10:9));
     if(!(i%3)) line(2,...radial(a+.09,12),...radial(a+.09,10));
   }
   line(1,cx,cy,17,24);line(9,cx,cy-1,17,23);line(10,cx,cy-2,18,23);
   const angle=f*Math.PI/8;
   // Rasterize one continuous strip in the hand's local axes. Translating parallel
   // 1px lines would leave two empty diagonals every time the hand reaches 45°.
   const sine=Math.sin(angle),cosine=Math.cos(angle);
   for(let dy=-10;dy<=10;dy++)for(let dx=-10;dx<=10;dx++){
     const along=dx*sine-dy*cosine,across=dx*cosine+dy*sine;
     if(along<0 || along>10.3 || Math.abs(across)>1.32)continue;
     dot(cx+dx,cy+dy,across<-.55?12:across>.55?1:13);
   }
   disc(1,cx,cy,2);box(3,22,26,3,3);box(4,22,26,2,2);dot(22,26,5);
 }

 outline(1,true);
 const out=new PNG({width:48,height:48}),seen=new Set();
 for(let i=0;i<b.length;i++)if(b[i]){
   const x=i%48,y=Math.floor(i/48);
   assert(x>=1&&x<=46&&y>=1&&y<=46,'edge '+id+' f='+f+' '+x+' '+y);
   seen.add(b[i]);out.data.set([...palette[b[i]],255],i*4);
 }
 assert(seen.size<=15);
 return out;
};
const sheet=new PNG({width:384,height:48*watch}),clock=new PNG({width:768,height:48}),store=[];
for(let id=0;id<names.length;id++){
 const hashes=new Set(),count=id===watch?16:8;
 for(let f=0;f<count;f++){
   const cell=P(id,f);
   PNG.bitblt(cell,id===watch?clock:sheet,0,0,48,48,f*48,id===watch?0:id*48);
   hashes.add(cell.data.toString('base64'));
 }
 assert.equal(hashes.size,count,names[id]+' duplicate frames');
 store.push({id,name:names[id],unique:hashes.size});
}
for(const dir of ['deliver','review'])fs.mkdirSync(dir,{recursive:true});
save('deliver/KingdomRelics.png',sheet);
save('deliver/RebirthEssence.png',clock);
fs.writeFileSync('review/relics-checks.json',JSON.stringify(store,null,2));
