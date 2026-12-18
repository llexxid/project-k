// Indexed pixel renderer shared by the review page and the sprite exporter.
// Each joint renders from its bind pose, so no frame is sampled from an earlier frame.
function makeRig(art,forge,sample){
 const {cos,sin,atan2,acos,PI,hypot,min,max,floor,ceil,round,abs}=Math;
 const W=512,H=512,O=48,rad=PI/180;
 const palette=art.palette.map(s=>s.match(/../g).map(v=>parseInt(v,16)));
 const parts=Object.fromEntries(Object.entries(art.parts).map(([k,[w,h,data]])=>[k,{w,h,b:Uint8Array.from(atob(data),c=>c.charCodeAt(0))}]));
 const chains=(typeof module!=='undefined'?require('./kinetics'):makeKinetics)(parts,W,H,O);
 const crowns={3:forge(3),5:forge(5)};
 const identity=palette.map((_,i)=>i);
 const shade=[0,1,1,2,3,4,5,6,7,8,10,10,11,12,13,14,15,16,17,18,19,3,21,22,23,24,26,26,27,28];
 const wingShade=shade.slice(); wingShade[13]=12;wingShade[14]=13;
 const rot=(x,y,a)=>[cos(a)*x-sin(a)*y,sin(a)*x+cos(a)*y];
 function paint(indexed){
   const buffer=new Uint8ClampedArray(indexed.length*4);
   for(let j=0;j<indexed.length;j++){
     const i=indexed[j];if(!i)continue;
     const rgb=palette[i];buffer[4*j]=rgb[0];buffer[4*j+1]=rgb[1];buffer[4*j+2]=rgb[2];buffer[4*j+3]=255;
   }
   return buffer;
 }
 const options={style:5,crownScale:100,crownX:0,crownY:0};
 function render(frame,settings={}){
  const s={...options,...settings},a=sample(frame);
  const pixels=new Uint8Array(W*H);
  // Nearest sample with a rigid rotation about the local bone anchor.
  function draw(part,X,Y,cx,cy,angle=0,sx=1,sy=1,ink=identity){
    const {b,w,h}=typeof part==='string'?parts[part]:part;
    const c=cos(angle),d=sin(angle), u=c/sx,v=d/sx,m=-d/sy,n=c/sy;
    const ox=X+(w/2-cx)*c*sx-(h/2-cy)*d*sy,oy=Y+(w/2-cx)*d*sx+(h/2-cy)*c*sy;
    const ex=(abs(w*c*sx)+abs(h*d*sy))/2,ey=(abs(w*d*sx)+abs(h*c*sy))/2;
    const L=max(0,floor(ox-ex)-1),R=min(W,ceil(ox+ex)+1),B=min(H-O,ceil(oy+ey)+1);
    for(let y=max(-O,floor(oy-ey)-1);y<B;y++){
      const dx=(y-Y)*v+cx+.5,dy=(y-Y)*n+cy+.5;
      for(let x=L;x<R;x++){
        const ix=floor((x-X)*u+dx),iy=floor((x-X)*m+dy);
        if(ix<0||ix>=w||iy<0||iy>=h)continue;
        const i=b[iy*w+ix];if(i)pixels[(y+O)*W+x]=ink[i];
      }
    }
  }
  function span(y,x1,x2,col){
    const j=(round(y)+O)*W;if(j<0||j>=pixels.length)return;
    pixels.fill(col,j+max(0,ceil(x1)),j+min(W,floor(x2)+1));
  }
  function oval(x,y,w,h,i){
   for(let j=ceil(y-h);j<=y+h;j++){
    const r=w*Math.sqrt(max(0,1-((j-y)/h)**2));
    if(floor(x+r)>=ceil(x-r))span(j,x-r,x+r,i);
   }
  }
  function poly(p,i){
   let l=ceil(min(...p.map(v=>v[1]))),b=floor(max(...p.map(v=>v[1])));
   for(let y=l;y<=b;y++){
    let xs=[];for(let j=0;j<p.length;j++){
     const [x1,y1]=p[j],[x2,y2]=p[(j+1)%p.length];
     if((y1<=y&&y<y2)||(y2<=y&&y<y1))xs.push(x1+(x2-x1)*(y-y1)/(y2-y1));
    }
    xs.sort((a,b)=>a-b);for(let j=1;j<xs.length;j+=2)span(y,xs[j-1],xs[j],i);
   }
  }
  const X=round(270+a.x),Y=round(322+a.y),p=a.pitch*rad;
  function onBack(x,y){const d=rot(x-270,y-322,p);return [X+d[0],Y+d[1]]}
  const hot=identity.slice();if(a.heat>.25){hot[15]=16;hot[16]=17;hot[17]=18;hot[18]=19;}
  if(a.heat>.75){hot[14]=15;hot[15]=17;hot[19]=20;hot[17]=19;}
  const eyeX=round(141+a.x+a.hx),eyeY=round(321+a.y+a.hy);
  const ha=a.head*rad;
  const onHead=(x,y)=>{const d=rot(x-41,y-48,ha);return [round(eyeX+d[0]),round(eyeY+d[1])]};
  // Wing roots sit at different depths along the shoulder girdle.
  const [fx,fy]=onBack(227,286),[nx,ny]=onBack(257,296);
  const leftWing=chains.wing(pixels,wingShade,fx,fy,true,a.left);
  const tx=331+a.x*.22,ty=365+a.y*.6+a.pitch*.72;
  chains.tail(pixels,identity,tx,ty,a.angles);
  const rearX=round(339+14*a.air),rearY=round(410-4*a.air);
  const hipX=373+a.x*.48+a.pitch*.48,hipY=322+a.y*.62+a.pitch*.64;
  chains.thigh(pixels,shade,hipX-21,hipY-9,rearX-17,rearY-6,.85,a.air);
  // Linear two-link inverse kinematics, elbow fixed to the outside of the body.
  function arm(ax,ay,wx,wy,claw,scale,ink){
   const A=27*scale,B=50.5*scale,dist=hypot(wx-ax,wy-ay);
   const dir=atan2(wy-ay,wx-ax),d=min(A+B-.03,max(B-A+.03,dist));
   const ang=dir-acos(max(-1,min(1,(A*A+d*d-B*B)/(2*A*d))));
   const ex=ax+A*cos(ang),ey=ay+A*sin(ang);
   const upper=ang-atan2(26,-8),lower=atan2(wy-ey,wx-ex)-atan2(42,-28);
   const extension=hypot(wx-ex,wy-ey)/B;
   oval(ex,ey,11*scale,10*scale,ink[3]);oval(wx,wy,9*scale,8*scale,ink[3]);
   draw('humerus',ax,ay,83,31,upper,scale,scale,ink);
   draw('forearm',ex,ey,75,57,lower,scale*extension,scale*extension,ink);
   draw('paw',wx,wy,47,99,claw,scale,scale,ink);
   const tip=rot(-43*scale,19*scale,claw);return [wx+tip[0],wy+tip[1]];
  }
  const [fa,fb]=onBack(232,329);
  arm(fa,fb,184+14*a.air,387-9*a.air,rad*(-12*a.air),.88,shade);
  // Hip overlap follows the front of the rib cage and the moving thigh.
  const drawLength=max(0,-a.x*.36);
  draw('body',X+drawLength*.58,Y,82,71,p,1.05+drawLength/173,1.04,hot);
  chains.thigh(pixels,identity,hipX,hipY,rearX,rearY+12,.98,a.air);
  const rightWing=chains.wing(pixels,identity,nx,ny,false,a.right);
  // A short curved cervical spine, with articulated throat plates and dorsal blades.
  const [jointX,jointY]=onHead(70,53),[sx,sy]=onBack(211,311);
  const arch=8+max(0,a.head)*.29+max(0,-a.hy)*.12;
  const vertebra=(u)=>[sx+(jointX-sx)*u+sin(u*PI)*a.hx*.3,sy+(jointY-sy)*u-sin(u*PI)*arch];
  for(let i=0;i<=8;i++){
   const u=i/8,[vx,vy]=vertebra(u),r=29-u*10;
   oval(vx,vy,r,r+2,1);oval(vx,vy-1,r-2,r+1,4);
  }
  for(let i=0;i<4;i++){
   const u=i/4,[xx,yy]=vertebra(u),r=29-9*u;
   const plate=(c,...args)=>{let v=[];for(let j=0;j<args.length;j+=2)v.push([xx+args[j]*(1-u*.23),yy+args[j+1]*(1-u*.23)]);poly(v,c)};
   plate(1,-17,0,19,-16,16,2,10,18,-1,28,-15,28,-21,5);
   plate(10,-16,0,16,-8,14,2,9,17,-2,26,-13,26);
   plate(12,-16,0,12,-8,11,5,7,14,-4,19,-12,20);
   plate(hot[16],-9,14,1,16,8,8,3,18,-6,22);
   plate(1,-17,-13,1,-32,31,-51,22,-21,5,2,-16,10);
   plate(3,-16,-13,1,-31,28,-48,20,-21,5,0,-15,8);
   plate(5,-16,-12,1,-31,28,-48,9,-19,-13,-4);
   plate(7,-14,-13,1,-31,28,-48,3,-27);
   plate(1,-17,-7,3,-15,23,-19,14,-3,-5,10,-18,13);
   plate(4,-15,-6,5,-14,20,-17,12,-4,-4,9,-15,10);
   plate(6,-15,-6,5,-14,19,-17,-7,-3,-15,2);
  }
  const [ax,ay]=onBack(302+a.lean,341);
  const paw=arm(ax,ay,260+a.reach+24*a.air,403-a.lift-11*a.air,(a.paw-13*a.air)*rad,1,identity);
  const hinge=onHead(52,66),open=(1-a.mouth)*.56;
  oval(...hinge,9,8,3);oval(...onHead(46,65),6,6,hot[17]);
  draw('jaw',...hinge,52,66,ha+open,1,1,hot);
  draw('skull',eyeX,eyeY,41,48,ha,1,1,hot);
  if(a.blink){
   const [ex,ey]=onHead(41,48);oval(ex,ey,8,4,4);oval(ex,ey+1,8,1,1);
  }
  const seat=onHead(43+s.crownX,40+s.crownY),crownAngle=ha-21*rad;
  if(s.style)draw(crowns[s.style],...seat,33,49,crownAngle,s.crownScale/100,s.crownScale/100);
  const mouth=onHead(24,71-11*(1-a.mouth));
  return {pixels,a,eye:[eyeX,eyeY],seat,mouth,paw:paw.map(round),crownAngle,leftWing,rightWing};
 }
 return {W,H,O,options,render,paint,crowns,palette};
}
if(typeof module!=='undefined') module.exports=makeRig;
