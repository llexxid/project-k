'use strict';
const fs = require('node:fs'), { PNG } = require('pngjs'), assert = require('node:assert/strict');
process.chdir(require('node:path').dirname(__dirname));
const icons = require('../review/relics-checks.json');
const sheet = PNG.sync.read(fs.readFileSync('deliver/KingdomRelics.png'));
const clock = PNG.sync.read(fs.readFileSync('deliver/RebirthEssence.png'));
assert.deepEqual([sheet.width,sheet.height,clock.width,clock.height],[384,576,768,48]);
assert.equal(icons.length,13);

// Use four-neighbour connectivity. A single diagonal contact is too fragile at HUD scale.
function regions(mask,ink) {
 const seen = new Uint8Array(mask.length), sizes = [];
 for(let i=0;i<mask.length;i++) {
   if(seen[i] || mask[i]!==ink) continue;
   let size=0;
   const stack=[i];seen[i]=1;
   while(stack.length){
     const j=stack.pop(), x=j%48;
     size++;
     for(const k of [j-48,j+48,x?j-1:-1,x<47?j+1:-1]) {
       if(!seen[k] && mask[k]===ink){seen[k]=1;stack.push(k)}
     }
   }
   sizes.push(size);
 }
 return sizes.sort((a,b)=>b-a);
}
function check(id) {
 const { name, unique }=icons[id],frames=id===12?16:8, im=id===12?clock:sheet;
 const colors=new Set(), cells=[], extent=[48,48,0,0], alpha=new Uint8Array(48*48);
 let holes=[], ink;
 assert.equal(unique,frames);
 for(let f=0;f<frames;f++) {
   const tag=name+' #'+f, cell=new Uint32Array(alpha.length), red=[];
   for(let y=0;y<48;y++)for(let x=0;x<48;x++){
     const i=y*48+x;
     const j=(im.width*((id===12?0:id*48)+y)+48*f+x)*4;
     const rgba=im.data.readUInt32BE(j);
     assert([0,255].includes(rgba&255),tag+' opacity');
     if(!f) alpha[i]=(rgba&255)?1:0;
     assert.equal(Number(Boolean(rgba&255)),alpha[i],tag+' silhouette '+x+','+y);
     if(!alpha[i])continue;
     assert(x>0&&x<47&&y>0&&y<47,tag+' cropped');
     cell[i]=rgba;colors.add(rgba);
     extent[0]=Math.min(extent[0],x);extent[1]=Math.min(extent[1],y);
     extent[2]=Math.max(extent[2],x);extent[3]=Math.max(extent[3],y);
     if(f && cell[i]!==cells[0][i]){
       if(id===1)assert([0x72261fff,0xb5281dff,0xd3371bff,0xff681cff,0xffc13cff,0xffe37fff].includes(rgba),tag+' heat outside the cracks');
       if(id===12)assert(Math.hypot(x-23,y-27)<=11,tag+' winder or case moved');
     }
     if(id===12 && rgba===0xda4032ff) red.push([x-23,y-27]);
   }
   if(id===12){
     const a=Math.PI*f/8;
     const [u,v]=[Math.sin(a),-Math.cos(a)];
     // Exclude the pivot from the test. The whole long hand must be opaque red or shadow.
     for(let y=-10;y<=10;y++)for(let x=-10;x<=10;x++){
       const projection=x*u+y*v;
       if(projection<3||projection>9.9||Math.abs(x*v-y*u)>1.15)continue;
       assert([0xda4032ff,0x862637ff,0x2c2226ff].includes(cell[(y+27)*48+x+23]),tag+' gap inside hand');
     }
     const tip=red.filter(([x,y])=>x*u+y*v>=9);
     assert(tip.length>0 && tip.every(([x,y])=>Math.abs(x*v-y*u)<1),tag+' clock hand angle');
   }
   if(!f) {
     const groups=regions(alpha,1);ink=groups[0];holes=regions(alpha,0).slice(1);
     assert.equal(groups.length,1,tag+' detached '+groups);
     // Only the hanging loops, gaps in the balance and horn cord are open.
     assert.equal(holes.length,({5:1,6:4,8:1,11:1})[id] || 0,tag+' unexpected holes '+holes);
     assert(holes.every(size=>size>=4),tag+' pinhole');
   }
   assert(!cells.some(prev=>prev.every((v,i)=>v===cell[i])),tag+' repeated pose');
   cells.push(cell);
 }
 assert(colors.size<=15,name+' palette');
 const changes=cells.map((cell,f)=>{
   const next=cells[(f+1)%frames];
   return cell.reduce((n,v,i)=>n+Number(v!==next[i]),0);
 });
 const seam=changes.at(-1),middle=changes.slice(0,-1).sort((a,b)=>a-b)[Math.floor((frames-1)/2)];
 assert(seam>=middle*.4 && seam<=middle*1.8,name+' wrap '+changes);
 return {name,frames,colors:colors.size,extent,ink,holes,changes};
}
const report=icons.map(({id})=>check(id));
for(const item of report)console.log(item.name,item.colors,'inks',item.changes.join(' '));
fs.writeFileSync('review/relic-edges.json',JSON.stringify(report,null,2));
