const fs=require('fs'),{PNG}=require('pngjs'),assert=require('assert');
process.chdir(require('path').dirname(__dirname));
const sheet=PNG.sync.read(fs.readFileSync('deliver/KingdomRelics.png')),coin=PNG.sync.read(fs.readFileSync('deliver/RebirthEssence.png'));
const names=require('../review/relics-checks.json');
let report=[];
for(let n=0;n<13;n++){
 const im=n===12?coin:sheet,colors=new Set(),hist=[],extent=[48,48,0,0],holes=[],parts=[];
 for(let f=0;f<(n<12?8:1);f++){
  const alpha=new Uint8Array(48*48);
  let pix=0;
  for(let y=0;y<48;y++)for(let x=0;x<48;x++){
   const i=4*(im.width*((n<12?48*n:0)+y)+48*f+x),a=im.data[i+3];
   if(!a)continue;
   assert.equal(a,255);
   colors.add(im.data.subarray(i,i+3).toString('hex'));pix++;alpha[y*48+x]=1;
   extent[0]=Math.min(extent[0],x);extent[1]=Math.min(extent[1],y);
   extent[2]=Math.max(extent[2],x);extent[3]=Math.max(extent[3],y)
  }
  hist.push(pix);
  for(let i=0;i<48*48;i++){
   if(alpha[i]===2)continue;
   let at=alpha[i],cells=[i],stack=[i];alpha[i]=2;
   while(stack.length){
    const j=stack.pop();
    for(let dx of [-1,0,1])for(let dy of [-1,0,1]){
     if(dx*dy&&!at)continue;
     const x=(j%48)+dx,y=Math.floor(j/48)+dy;
     if(x<0||x>=48||y<0||y>=48)continue;
     const q=y*48+x;if(alpha[q]===at){cells.push(q);stack.push(q);alpha[q]=2}
    }
   }
   if(cells.length<250)(at?parts:holes).push([f,i%48,Math.floor(i/48),cells.length]);
  }
 }
 assert(colors.size<=15);
 const data={name:n<12?names[n].name:'환생 정수',colors:colors.size,inkBounds:extent,hist,holes,parts};report.push(data);
 console.log(n,data.name,data.colors,extent.join(','),'holes',JSON.stringify(holes.filter(a=>a[0]===0||a[3]===1).slice(0,6)),'fx',JSON.stringify(parts.filter(a=>a[0]===2).slice(0,6)));
}
fs.writeFileSync('review/relic-edges.json',JSON.stringify(report,null,2));
