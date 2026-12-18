'use strict';
// Integer pixel canvas. Tile coordinates begin at zero in the upper left.
function pixel(w=48,h=w){
 const b=new Uint8Array(w*h),round=Math.round;
 function dot(x,y,c){x=round(x);y=round(y);if(x>=0&&x<w&&y>=0&&y<h)b[w*y+x]=c}
 function box(c,x,y,ww,hh){for(let i=0;i<hh;i++)for(let j=0;j<ww;j++)dot(x+j,y+i,c)}
 function oval(c,cx,cy,rx,ry=rx){for(let j=Math.ceil(cy-ry);j<=cy+ry;j++){const t=rx*Math.sqrt(Math.max(0,1-((j-cy)/ry)**2));for(let i=Math.ceil(cx-t);i<=cx+t;i++)dot(i,j,c)}}
 function line(c,...p){
  for(let i=0;i<p.length-2;i+=2){
   let x=p[i],y=p[i+1],dx=p[i+2]-x,dy=p[i+3]-y,n=Math.max(Math.abs(dx),Math.abs(dy),1);
   for(let j=0;j<=n;j++)dot(x+dx*j/n,y+dy*j/n,c)
  }
 }
 function poly(c,...p){
  for(let y=0;y<h;y++){
    const xs=[];
    for(let j=0;j<p.length;j+=2){
     const l=(j+2)%p.length,x1=p[j],y1=p[j+1],x2=p[l],y2=p[l+1];
     if((y1<=y&&y<y2)||(y2<=y&&y<y1))xs.push(x1+(x2-x1)*(y-y1)/(y2-y1));
    }
    xs.sort((a,b)=>a-b);for(let i=0;i<xs.length;i+=2)for(let x=Math.ceil(xs[i]);x<=xs[i+1];x++)dot(x,y,c)
  }
  line(c,...p,p[0],p[1])
 }
 function outline(c=1,diag=false){
  const raw=b.slice();
  for(let i=0;i<raw.length;i++)if(raw[i]){
   const x=i%w,y=Math.floor(i/w);
   for(let dy=-1;dy<=1;dy++)for(let dx=-1;dx<=1;dx++)if((diag||dx*dy===0)&&!raw[i+dx+w*dy])dot(x+dx,y+dy,c)
  }
 }
 return {w,h,b,dot,box,oval,line,poly,outline}
}
module.exports=pixel;
