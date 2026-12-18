'use strict';
const fs=require('fs'),{createCanvas,GlobalFonts,loadImage}=require('@napi-rs/canvas');
const names=require('../review/relics-checks.json'),path=require('path');
process.chdir(path.dirname(__dirname));
if(fs.existsSync('C:/Windows/Fonts/malgun.ttf'))GlobalFonts.registerFromPath('C:/Windows/Fonts/malgun.ttf','Malgun');
(async()=>{
 const sheet=await loadImage('deliver/KingdomRelics.png'),coin=await loadImage('deliver/RebirthEssence.png');
 for(let f=0;f<8;f++){
  const c=createCanvas(736,692),g=c.getContext('2d');g.imageSmoothingEnabled=false;
  g.fillStyle='#211c18';g.fillRect(0,0,736,692);
  g.font='bold 25px Malgun';g.fillStyle='#f4c86b';g.fillText('왕국의 유물',28,46);
  g.font='16px Malgun';g.fillStyle='#d5c4a5';g.fillText('환생 정수',576,44);g.drawImage(coin,656,12,48,48);
  g.fillStyle='#9c7a4b';g.fillRect(26,67,684,2);
  for(let n=0;n<12;n++){
   const x=28+n%4*174,y=90+Math.floor(n/4)*198;
   g.fillStyle='#9c7a4b';g.fillRect(x,y,158,156);g.fillStyle='#30271f';g.fillRect(x+2,y+2,154,152);
   g.fillStyle='#efe2c3';g.fillRect(x+4,y+4,150,148);
   g.drawImage(sheet,f*48,n*48,48,48,x+7,y+6,144,144);
   g.font='bold 17px Malgun';g.textAlign='center';g.fillStyle='#f7eed7';g.fillText(names[n].name,x+79,y+182)
  }
  fs.writeFileSync('review/catalog-'+f+'.png',c.toBuffer('image/png'));
 }
 const canvas=createCanvas(1152,1728),g=canvas.getContext('2d');g.imageSmoothingEnabled=false;
 g.fillStyle='#493827';g.fillRect(0,0,1152,1728);
 for(let x=0;x<8;x++)for(let y=0;y<12;y++){
  g.fillStyle=x%2?'#46362a':'#211c18';g.fillRect(x*144,y*144,144,144);
  g.drawImage(sheet,x*48,y*48,48,48,x*144,y*144,144,144)
 }
 fs.writeFileSync('review/motion-tiles.png',canvas.toBuffer('image/png'))
})()
