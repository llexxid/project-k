// The same 32px grass, path corners, plants and masonry as the main campaign.
// Run from Tools/RealmArt. Draw the perimeter only, leaving the attack lanes clear.
const fs = require('fs'), path = require('path'), {PNG} = require('pngjs');
const base = path.resolve(__dirname, '../../../Assets/_Project/Art/Environment');
const tiles = name => PNG.sync.read(fs.readFileSync(path.join(base,name+'.png')));
const field = tiles('Forest/Sprites/Forest-Prairie_32PPU');
const keep = tiles('Dungeon/Sprites/Dungeon_Tileset');
const width = 360, height = 640;
const out = new PNG({width,height});
const rgb = (src,x,y) => src.data.readUInt32BE((src.width*y+x)*4) >>> 8;
const blend = (a,b,p) => [16,8,0].reduce((n,i)=>n|(Math.round((a>>i&255)*(1-p)+(b>>i&255)*p)<<i),0);
const ink=0x393339, pathColor=0xd6ba95, grass=0x6da03f;
function point(x,y,c) {
 if (x>=0 && x<width && y>=0 && y<height) out.data.writeUInt32BE(c*256+255,(y*width+x)*4);
}
function box(x,y,w,h,c) {
 for(let j=0;j<h;j++) for(let i=0;i<w;i++) point(x+i,y+j,c);
}
function tile(src,sx,sy,w,h,x,y,palette=c=>c) {
 for(let j=0;j<h;j++) for(let i=0;i<w;i++) {
  const u=sx+i,v=sy+j;
  if(!src.data[(u+v*src.width)*4+3]) continue;
  const c=palette(rgb(src,u,v),i,j);
  if(c!=null) point(x+i,y+j,c);
 }
}
// Contour steps in the original 3x3 prairie road set.
const left = [3,3,3,3,3,3,3,2,1,0,0,0,0,0,1,2,3,3,3,3,3,3];
const right= [7,7,7,7,7,7,7,8,9,10,10,10,10,10,9,8,7,7,7,7,7,7];
box(0,0,width,height,grass);
for(let j=1;j<21;j++){
 const y=j*32-20;
 for(let i=left[j];i<=right[j];i++){
  const x=i*32+4;
  const side = i===left[j]?0:i===right[j]?2:1;
  const t = i<left[j-1] || i>right[j-1] ? 0 : i<left[j+1] || i>right[j+1] ? 2 : 1;
  tile(field,160+side*32,t*32,32,32,x,y);
 }
}
box(0,0,width,20,grass);
for(let y=0;y<20;y++) for(let x=0;x<width;x++) point(x,y,rgb(out,x,32+y));
function plant(x,y,sx,sy,w,h) { tile(field,sx,sy,w,h,x-Math.floor(w/2),y-h); }
const oak=(x,y)=>plant(x,y,479,544,66,65);
const stump=(x,y)=>plant(x,y,287,551,37,59);
const pine=(x,y)=>plant(x,y,453,482,54,62);
const snag=(x,y)=>plant(x,y,350,483,36,62);
const bush=(x,y)=>plant(x,y,395,497,43,48);
const stone=(x,y)=>plant(x,y,222,673,36,31);
const tufts=(x,y)=>plant(x,y,230,648,21,13);
function rock(x,y,n=0) {
 const sizes=[[138,137,16,12],[164,164,21,17],[130,161,24,14],[165,136,21,15]];
 const [a,b,w,h]=sizes[n]; tile(keep,a,b,w,h,x,y,c=>blend(c,0x8c6b58,.28));
}
const stones=[0x897d72,0x998978,0x8a827b,0xa09182,0x92857c,0x796f69];
const trim=0xb9a896;
function brick(x,y,w,h,n,dark=false) {
 const face=stones[n%stones.length];
 box(x,y,w,h,ink);box(x+1,y+1,w-1,h-1,dark?blend(face,ink,.36):face);
 box(x+1,y+1,w-2,1,dark?face:trim);
 box(x+1,y+2,1,h-3,dark?face:blend(face,trim,.58));
 box(x+w-2,y+h-2,2,2,0x605859);
 if(n%4===2) box(x+w-5,y+3,2,1,0x706769);
}
function wall(x,y,len,high) {
 box(x,y,len*16,4,0x565c36);
 for(let i=0;i<len;i++) {
  for(let j=0;j<high[i];j++) brick(x+16*i,y-8*(j+1),16,8,i*7+j*3,j===0);
  if(high[i]===0)continue;
  const top=y-high[i]*8;
  brick(x+16*i,top-6,16,6,i*3+1);
  if(high[i]>=4 && i%2===0) brick(x+16*i+1,top-15,14,9,i);
  box(x+16*i,top-1,16,2,0x5b5150);
 }
}
function tower(x,y,broken) {
 box(x-1,y,52,5,0x555b36);
 for(let j=0;j<8;j++) {
  let start=x, end=x+48;
  if(broken && j>=6)end-=j===6?12:25;
  for(let i=0;start<end;i++){
   const w=Math.min(end-start,!i && j%2?8:16);
   brick(start,y-8*(j+1),w,8,j*5+i+3,i===0 || j===0 || broken && j>=5);
   start+=w;
  }
 }
 for(let i=0;i<3;i++){
  const bottom=y-61+(broken?i*8:0);
  brick(x+i*18-3,bottom-9,18,9,i+4);
  if(!broken || i===0)brick(x+i*18,bottom-21,12,12,i+1);
 }
 box(x+18,y-44,12,23,0x635656);box(x+20,y-46,8,23,ink);
 box(x+20,y-46,8,4,0x29272c);box(x+18,y-23,12,2,trim);
 brick(x-2,y-8,26,8,3);brick(x+24,y-8,26,8,4);
}
function pennant(x,y){
 box(x-2,y-2,25,4,ink);box(x-1,y-1,23,1,0xe4b563);
 for(let i=0;i<21;i++){
  const h=26+Math.floor(Math.min(i,20-i)*.63);
  box(x+i,y+1,1,h,ink);
  if(i>0&&i<20)box(x+i,y+1,1,h-1,i===2||i===18?0xd0a45e:i<6?0x234562:0x305f7b);
 }
 box(x+6,y+11,9,6,0xffca71);box(x+7,y+12,2,2,0x305f7b);box(x+12,y+12,2,2,0x305f7b);
 box(x+10,y+9,1,3,0xffca71);box(x+6,y+18,9,1,0xffca71);
}
// The upper gateway and a few worn setts at the foot of the southern wall.
function sett(x,y,w,h,shade){
 const edge = blend(pathColor,0x82664d,shade);
 const top = blend(pathColor,0xeadaa8,shade);
 box(x+2,y,w-4,h,edge);box(x,y+2,w,h-4,edge);
 box(x+1,y+1,w-2,h-3,edge);box(x+2,y+1,w-4,h-4,top);
 box(x+1,y+2,w-2,h-5,top);
 box(x+3,y+2,w-6,h-5,blend(pathColor,0xa99782,shade));
}
for(const [x,y,n] of [[114,121,5],[112,134,6],[116,147,6],[110,160,6],[122,173,4],[173,186,3],[202,199,1],
 [117,504,1],[129,519,2],[204,532,1],[119,545,5],[116,558,6],[110,571,6],[114,584,6],[111,597,6],[112,610,6],[114,623,6],[110,636,6]]){
 for(let i=0;i<n;i++) {
  if ((i*3+y)%13<2 || (y===147 && i===3)) continue;
  sett(x+23*i,y,22,12,.14+((i+y)%4)*.045);
 }
}
for(let [x,y] of [[12,54],[74,72],[309,74],[358,64],[43,118],[294,120]])pine(x,y);
oak(100,84);oak(324,87);bush(42,65);
wall(-7,164,8,[5,5,3,2,3,3,4,5]);wall(242,164,8,[4,4,5,4,2,2,3,4]);
tower(77,183,false);tower(236,182,true);
pennant(90,132);pennant(246,137);snag(51,189);bush(15,183);stump(303,197);oak(353,183);
stone(78,190);tufts(17,205);rock(116,183);rock(133,192,3);rock(217,177,2);rock(268,185,1);rock(38,168,0);rock(275,167,2);
tufts(303,220);stone(21,238);rock(55,218,0);rock(304,236,3);
tufts(46,253);tufts(24,447);tufts(327,449);stone(337,477);
stump(28,488);rock(52,481,0);rock(286,495,2);bush(353,509);
wall(-18,550,6,[3,4,3,3,1,1]);wall(274,550,6,[1,2,3,4,4,3]);
pennant(325,513);rock(80,533,1);rock(250,550,0);
pine(24,588);snag(81,594);stone(47,605);oak(309,617);pine(345,592);bush(10,631);
// Temper the bright meadow with ochre and sage, keeping the familiar two-tone road.
for(let y=0;y<height;y++) for(let x=0;x<width;x++){
 let c=rgb(out,x,y);
 if(c===grass)c=0x84994e;
 else if(c===pathColor)c=0xd1b28d;
 else if((c>>8&255)>(c>>16)*1.19)c=blend(c,0x9b844a,.32);
 point(x,y,c);
}
fs.mkdirSync('deliver',{recursive:true});
fs.writeFileSync('deliver/AshenCourt.png',PNG.sync.write(out));
