'use strict';
const fs = require('fs'), path = require('path'), {PNG} = require('pngjs');
const plate = PNG.sync.read(fs.readFileSync(path.join(__dirname,'../assets/courtyard.png')));
const width=360, height=640;
if(plate.width!==width||plate.height!==height)throw Error('courtyard.png must be 360x640');
const out = new PNG({width,height});
const {min,max,round,abs,floor} = Math;
const rgb=(src,x,y)=>src.data.readUInt32BE((src.width*y+x)*4)>>>8;
const mix=(a,b,p)=>[16,8,0].reduce((n,i)=>n|(round((a>>i&255)*(1-p)+(b>>i&255)*p)<<i),0);
const clamp=n=>min(1,max(0,n));
function ramp(stops,t){
 const i=min(stops.length-2,floor(clamp(t)*(stops.length-1)));
 return mix(stops[i],stops[i+1],clamp(t)*(stops.length-1)-i);
}
function point(x,y,c) {
 if(x>=0&&x<width&&y>=0&&y<height)out.data.writeUInt32BE(c*256+255,(y*width+x)*4);
}
const lift=80;
const dusk=[0x222b43,0x39405d,0x784457,0xc64e38,0xffa044,0xffe591];
const haze=[0x252335,0x5c3a45,0x925350,0xc67149,0xe78551,0xffbb6e];
const ash=[0x201d26,0x2b242e,0x503e44,0x725c5b,0x907872,0xb59678,0xe8ac76,0xffdd9e];
const chalk=[0x453438,0x6e5b5b,0x88746a,0x9e8a79,0xb69d85,0xe2bd94];

// The two banks of cloud and the keep share a plate with the left arcade.
// Separate them along its original silhouette to lift the horizon clear of the wings.
function arcade(x,y){
 if(y<94||y>240||x>64)return false;
 if(y<=105){
   const top=x<7?103-floor(x/2):x<16?97+floor(abs(10-x)/2):x<23?100-floor((x-16)/3):x<32?94+floor(abs(27-x)/2):94+floor(abs(x-35)/2);
   return y>=top&&x<=47;
 }
 if(y<=112)return x<=[47,54,55,57,59,61,62][y-106];
 if(y<=132)return x<=(y===113?63:y<=126?64:y===127?61:59);
 if(y<=168){
   const edge=[45,43,41,40,39,38,37,36,36,34,34,34,32,32,32,31,30,30,30,30,29,29,28,28,27,27,27,27,26,26,26,26,25,25,25,26][y-133];
   if(x<=edge)return true;
   if((y<=154&&x>=37&&x<=40)||(y<=162&&x>=46&&x<=59)){
     const c=rgb(plate,x,y);
     return (c>>16)>(c&255)||(c&255)<=95;
   }
   return false;
 }
 if(y<=179)return x<=[29,30,30,30,30,30,30,30,31,37,44][y-169];
 if(y<=187)return x<=[49,50,50,51,51,51,50,49][y-180];
 if(y<=211)return x<=45;
 // Charred tears along the hem, below the heraldry.
 if(x<=23)return true;
 return x<=45&&y<=[226,221,223,226,227,230,232,229,225,235,240,239,235,231,226,228,223,217,219,221,223,221][x-24];

}
function wall(c,tone) {
 const r=c>>16,g=c>>8&255,b=c&255;
 return b>g&&b>r?mix(c,0x1d182b,.19):ramp(ash,tone/212);
}
for(let y=0;y<height;y++)for(let x=0;x<width;x++){
 const front=arcade(x,y);
 let v=front?y:y+lift;
 if(v>=357)v=round(357+(y-357+lift)*282/(282+lift));
 let u=x;
 if(!front&&v>=94&&v<165&&x<66)u=67+round((65-x)*.55);
 else if(!front&&v>=165&&v<253&&x<53)u=55+floor((52-x)*.12);
 const c=rgb(plate,u,v),r=c>>16,g=c>>8&255,b=c&255,tone=(r*2+g*3+b)/6;
 const horizon=v<238||v<261&&(b>=g||r>g);
 let color;
 if(front){
  color=wall(c,tone);
  if(y>=212&&x>=24)color=mix(color,0x211a27,.72*clamp((y-213)/14));
 }
 else if(horizon&&b>g&&g>r&&u>=43&&u<=127&&v>=200&&g<133)color=ramp(haze,(tone-56)/180);
 else if(horizon)color=ramp(dusk,(tone-56)/157);
 else if(v<357){
  if(r>g||b>g&&r<39&&(x<120||x>318))color=wall(c,tone);
  else color=ramp(haze,(tone-47)/130);
 }else if(v>=528&&((x<65||x>275)&&b>=r||v>=578&&tone<108))color=wall(c,tone);
 else color=ramp(chalk,(tone-63)/147);
 if(!front&&!horizon&&v<357&&g>r&&g>b)color=mix(color,0xffb351,.18*clamp((356-v)/86));
 if(!front&&v>=357){
   const light=clamp((372-y)/100)*clamp(1-abs(x-85)/220);
   const shade=clamp((y-448)/100)*.12+clamp((abs(x-160)-112)/85)*.29;
   color=mix(mix(color,0xffbf71,light*.38),0x352b40,shade);
 }
 point(x,y,color);
}

// Warm smoke rolls off the eastern belfry. Keep the upper contour broken and the lee edge lit.
const plume=[
'                                      ::**##**::  **   :   ',
'                                 :***##########::::   ',
'                              :*##############*::::  ',
'                           **###################*:: :::: ',
'                     ::  **###################**:   :   ',
'                  :***#######################*:  :::',
'               :**#######################*:: :::',
'             :**######################*::::    ',
'             **#######################*:   :: ',
'          ::**##################*::: :  ',
'       : :*###################***::    ',
'          **#############***:* :   ',
'          :**#########*::   ::',
'        :*###########*:  ',
'    :  **##########:  :',
'     :*#########*::   ',
'    :*#########:::  ',
'     *########**: ',
'    :**#######*  : ',
'     :*#######*: ',
'     :**######*  ',
'    :**####*::  ',
'    **#####*: ',
'  :*######*   ',
'  *######*  ',
' :*######: ',
'  *######*  ',
'  **#####: ',
'   **####* ',
'   :*####* ',
'     *##*:',
'     :**: '];
function smoke(x,y,opacity){
 plume.forEach((row,j)=>[...row].forEach((key,i)=>{
   if(key===' ')return;
   const u=x+i,v=y+j;
   const f=key==='#' ? .76 : key==='*' ? .49 : .23;
   point(u,v,mix(rgb(out,u,v),j>25?0x854137:0x35273a,opacity*f*clamp((j+1)/16)));
 }));
}
function glow(x,y,radius,color,strength){
 for(let j=-radius;j<=radius;j++)for(let i=-radius;i<=radius;i++){
  const w=clamp(1-Math.hypot(i,j)/radius);
  if(w&&x+i>=0&&x+i<width)point(x+i,y+j,mix(rgb(out,x+i,y+j),color,strength*w*w));
 }
}
function stamp(x,y,rows,palette){
 rows.forEach((row,j)=>[...row].forEach((k,i)=>{if(palette[k])point(x+i,y+j,palette[k]);}));
}
const fire={r:0xc44b30,t:0xe5632a,o:0xff9a32,y:0xffcb64,w:0xffe89c};
smoke(104,197-lift,.82);
smoke(73,199-lift,.34);
glow(110,235-lift,19,0xff6922,.5);
glow(82,235-lift,16,0xff6922,.46);
stamp(105,220-lift,[
'         t',
'       r ',
'        r',
'        t',
'       to',
'      tot',
'     tot r',
'    tootrr',
'    tyytot',
' rt oyyot',
'  ttooyto ',
'  otowyt  ',
'  yotwot  ',
'  yo yo  t',
'  yy yy  y',
'  oy oy  o',
'  tt  t   '],fire);
stamp(77,222-lift,[
'    t    ',
'   r     ',
'   t  t  ',
'  rt  r  ',
'  tott   ',
' tyoott  ',
' toyooto ',
' trotrtr ',
'  r t   r',
'         ',
' r y  oy ',
'   o  oo '],fire);
for(const [x,y] of [[62,244],[71,245],[84,251],[88,249],[92,247],[98,248],[113,244],[121,248],[147,261],[151,262],[154,260],[286,263],[291,265],[295,263]]){
 glow(x,y-lift,6,0xff611e,.6);
 point(x,y-lift,0xffbd5e);
 point(x+1,y-lift,0xe66434);
}
// Reuse the bronze fire baskets and the glyph from the original animated stage.
const {createCanvas}=require('@napi-rs/canvas');
if(!global.window)global.window=global;
require('./scenery');
const ctx=createCanvas(width,height).getContext('2d');
window.AshScenery.draw(ctx,0);
function prop(sx,sy,w,h,x,y){
 const data=ctx.getImageData(sx,sy,w,h).data;
 for(let j=0;j<h;j++)for(let i=0;i<w;i++){
  const n=(j*w+i)*4;
  if(!data[n+3]||j>=70&&data[n+3]<170)continue;
  const u=x+i,v=y+j;
  point(u,v,mix(rgb(out,u,v),(data[n]<<16)+(data[n+1]<<8)+data[n+2],data[n+3]/255));
 }
}
prop(25,194,19,22,25,194);
prop(310,548,19,32,310,round(357-lift+191*(282+lift)/282));
function shadow(x,y,w,h){
 for(let j=-h;j<=h;j++)for(let i=-w;i<=w;i++){
  if((i/w)**2+(j/h)**2>1||x+i<0||x+i>=width)continue;
  point(x+i,y+j,mix(rgb(out,x+i,y+j),0x2c1d27,.37));
 }
}
shadow(50,373-lift,16,3);
prop(0,283,57,77,30,302-lift);
stamp(25,216,[
'                r',
'               rrt',
'               r  t',
'              ro   t',
'          r  r  ',
' t      r    t',
' rr    rt  rr',
'  r    r    o',
'   t  rr    t',
'    rt  r   ',
'     r  t  r',
'     t  r  t',
'        r  r',
'        t  ',
'        r  ',
'        t  ',
'        rt ',
'         o ',
'         r '],{r:0x7f3a33,t:0xd35a30,o:0xff9434});

// Splintered flagstones just outside the fighters' paths. A sunlit lower lip
// on the long breaks keeps them distinct from the lava telegraphs.
function fissure(path,deep){
 for(let i=2;i<path.length;i+=2){
  const x=path[i-2],y=path[i-1],dx=path[i]-x,dy=path[i+1]-y;
  const steps=max(abs(dx),abs(dy));
  for(let j=0;j<steps;j++){
   const u=x+round(j*dx/steps),v=y+round(j*dy/steps);
   const f=(deep ? .7 : .45)*(1-(i-2+j/steps*2)/path.length);
   if(dx>0&&deep)point(u,v+1,mix(rgb(out,u,v+1),0xffc58b,f*.66));
   point(u,v,mix(rgb(out,u,v),0x211828,f));
  }
 }
}
fissure([0,309,8,308,14,311,24,311,28,310,41,315,49,315,51,318,65,319,79,327,85,326,90,328,105,329],true);
fissure([14,311,20,316,25,317,25,320,36,325,38,333,41,334,45,339],false);
fissure([24,311,30,307,43,305,45,303,49,303,58,299,73,298],false);
fissure([359,305,350,306,344,309,331,311,329,314,322,316,318,319,305,318,297,321],true);
fissure([0,492,10,493,18,492,24,496,35,497,39,499,47,498,57,504,74,507,78,510,88,510,103,520,120,521,125,525],true);
fissure([35,497,41,493,57,493,64,489,83,489,85,485,91,484,101,480],false);
fissure([74,507,72,511,77,515,74,519,74,526,68,530],false);
fissure([353,493,329,493,322,490,304,492,289,489,281,484,257,484,250,480,226,479],true);
fissure([322,490,324,485,319,479,318,473,315,472,313,467],false);
fissure([289,489,278,496,270,497,267,500,253,501,248,506,235,507,225,512],false);
const stone={K:0x4e4043,S:0x574248,s:0x695358,b:0x866c65,h:0xaa8f74,H:0xc9a37c,d:0x493841};
const rubble=[
 ['     KKK','  KKKHHhKK',' KHHhbhhhhKK',' KhhhbbbhbbK',' KsshhbKKKsK',' KSsKsKsssKK','  KSSsKSKK','   KKKKK '],
 ['   KKKK',' KKhhbhK',' KbbsbsK','  KSSSK ','   KKK  '],
 ['  hhhb',' shhbsK','  KSSK'],
 ['       KKKKKK','     KKHhhhbhKKKK','    KHHhbbbbbhhhbKK','  KKhbbbHHhbbbbhbbK',' KHHhhhhhbhbbbhbbKK',' KbHHhbbbbbbbbKKKsK',' KsbHHHhhbbKKKsssdK',' KssbsbhKKKssSSSdKK',' KSsKssKsssssSdKK',' KSSsSSKsSSKKKK','  KSKSSKKKK','   KKKK'],
];
for(const [x,y,type] of [
 [3,282,3],[15,288,0],[26,291,2],[20,296,1],[9,302,0],[29,303,2],[40,298,2],[66,286,1],[71,282,2],
 [331,285,0],[350,286,3],[348,293,1],[329,293,2],[314,289,1],
 [4,486,3],[21,493,1],[14,490,0],[39,502,1],[32,505,1],[51,510,2],[56,501,2],
 [264,509,2],[284,503,1],[290,502,3],[308,507,2],[317,497,1],[330,495,0],[346,493,2]
]){
 const w=[6,4,3,9][type];
 shadow(x+w+2,y+rubble[type].length-1,w+1,type===3?2:1);
 stamp(x,y,rubble[type],stone);
}

fs.mkdirSync('deliver',{recursive:true});
fs.writeFileSync('deliver/AshenCourt.png',PNG.sync.write(out));