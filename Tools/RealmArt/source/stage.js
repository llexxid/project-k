// Shadows sit on the arena plane. Only the world camera takes an impact.
// The optional sample raid HUD is composed in screen coordinates afterwards.
function makeStage(rig,background,createCanvas,ImageData,actors,fx,scenery,hud=RaidHUD){
 const sprite=createCanvas(512,512),s=sprite.getContext('2d');
 const plate=createCanvas(360,640),v=plate.getContext('2d');
 const world=createCanvas(360,640),c=world.getContext('2d');
 const scene=createCanvas(360,640),post=scene.getContext('2d');
 const effects=createCanvas(640,640),e=effects.getContext('2d');e.translate(130,0);
 const {round,abs,sin,cos,PI,max,min}=Math;
 for(const ctx of [s,c,v,e,post])ctx.imageSmoothingEnabled=false;
 function glow(ctx,x,y,r,color,power,sy=1){
  if(power<=0)return;ctx.save();ctx.translate(x,y);ctx.scale(1,sy);
  const g=ctx.createRadialGradient(0,0,0,0,0,r);
  g.addColorStop(0,'rgba('+color+','+power+')');g.addColorStop(1,'rgba('+color+',0)');
  ctx.fillStyle=g;ctx.fillRect(-r,-r,2*r,2*r);ctx.restore();
 }
 function shadow(x,y,w,h,a){
  c.fillStyle='rgba(26,13,37,'+max(0,a)+')';c.beginPath();c.ellipse(x,y,w,h,0,0,2*PI);c.fill();
 }
 function spark(ctx,x,y,r){
   ctx.fillStyle='#ffe998';ctx.fillRect(x-r,y-1,r*2+1,3);ctx.fillRect(x-1,y-r,3,r*2+1);
   ctx.fillStyle='#fff9de';ctx.fillRect(x-2,y-2,5,5);
 }
 function bolt(context,j,x,y,age){
   if(age<0||age>.12)return;
   const n=round(age*32),alpha=max(0,1-age/.12);
   context.save();context.globalAlpha=alpha;
   for(let pass=0;pass<2;pass++){
    context.fillStyle=pass?'#f1ffff':'#31dcf6';
    let from=x;
    for(let k=1;k<=10;k++){
     const to=k===10?x:x+round((sin(20*j+k*12.4+3*n)+sin(k*75))*8);
     for(let i=0;i<13;i++){
      const dx=round(from+(to-from)*i/13);
      context.fillRect(dx-(pass?0:2),y-130+(k-1)*13+i,pass?2:6,1);
     }
     from=to;
    }
   }
   spark(context,x,y,10);context.restore();
 }
 function counter(r){
   const t=r.a.time;
   const [x,y]=r.eye;
   for(const at of [1.18,1.91,2.41,2.93,3.44,4.15,4.92,5.55,6.83,7.42,9.04,10.31]){
    const u=(t-at)/.26+1;
    if(u<0||u>1.24)continue;
    const tx=x+14,ty=y+15;
    if(u<=1){
     const px=round(48+u*(tx-48)),py=round(441+u*(ty-441)-36*sin(u*PI));
     e.fillStyle='#57d4f3';e.fillRect(px-2,py-2,5,5);e.fillStyle='#d8ffff';e.fillRect(px-1,py-1,3,3);
     e.fillRect(px-4,py+2,1,2);e.fillRect(px-6,py+5,1,1);
    }else spark(e,tx,ty,round(7*(1.24-u)/.24));
   }
   for(let j=0;j<3;j++)bolt(e,j,x+36+j*25,y-2-j*6,t-9.53-j*.075);
 }
 function render(frame,cfg={}){
  const r=rig.render(frame,cfg),a=r.a,t=a.time;
  const {flyX,flyY,heat}=a;
  s.putImageData(new ImageData(rig.paint(r.pixels),512,512),0,0);
  v.drawImage(background,0,0);if(cfg.props!==false)scenery.draw(v,t);
  c.drawImage(plate,0,0);
  const visibility=max(0,1+flyY/460),body=1-a.air,weight=a.right.drive;
  const cast=cfg.effects!==false;
  shadow(285+flyX*.38,408,165,23,.27*visibility);
  shadow(274+a.x*.35,410,118,15,.33*visibility);
  shadow(338,424,38,6,.53*body);shadow(316,406,28,5,.45*body);
  shadow(171,407,41,6,.54*body);
  shadow(246+a.reach,425,39,6,.57*body*max(0,1-a.lift/58));
  shadow(207+a.x*.6,397,139-weight*21,14,.14*visibility*max(0,weight+.19));
  if(cast){
    glow(c,237+a.x,402,91,'255,83,18',visibility*(.13+heat*.23),.34);
    // The travelling edge reaches the floor after the root reverses direction.
    for(const [when,strength] of [[.59,1.18],[2.66,1.04],[4.68,.54],[6.06,.40],[7.62,.37],[10.89,1.32],[11.56,.46]]){
     WeightFX.draw(c,'wing',t-when,200,409,strength);
    }
  }
  c.drawImage(sprite,flyX,flyY-rig.O);
  const [x,y]=r.mouth;
  e.clearRect(-130,0,640,640);
  if(cast){
   glow(c,241+a.x+flyX,345+a.y+flyY,45,'255,97,6',.13+heat*.23);
   glow(c,r.eye[0]+flyX,r.eye[1]+flyY,15,'255,65,10',.26+.35*heat);
   if(a.effect==='breath'){
    const u=max(0,min(1,(a.t-2)/10));
    if(a.t>=2&&a.t<14){
      for(let i=0;i<19;i++){
        const b=PI*(.26+1.18*i/19)+.9*u,d=(62+(i%5)*6)*(1-u);
        e.fillStyle=['#ff7121','#ffc342','#fff994'][i%3];e.fillRect(round(x+d*cos(b)),round(y+d*sin(b)),2,2);
      }
      for(let j=0;j<3;j++){
        const d=min(1,max(0,(u-j*.14)*1.5));
        glow(c,241+a.x+(x-241-a.x)*d,330+a.y+(y-330-a.y)*d-14*sin(d*PI),22,'255,119,14',.42*heat);
      }
      if(u>.6)spark(e,x,y,round(12*(u-.6)/.4));
    }
    glow(c,x,y,44,'255,131,16',.64*heat);
    const dest=round(a.sweep);
    fx.breath(e,x,y,dest,443,a.age);
    glow(c,dest,441,112,'255,71,7',max(0,a.impact*.65),.66);
   }
   if(a.effect==='slash'){
    // The slash starts at the raised paw and turns into a ground scrape.
    fx.slash(e,170,339,62,420,a.age);
    WeightFX.draw(e,'rake',(a.t-13)/16,131,425,1.06);
   }
   if(a.effect==='roar')fx.roar(e,x,y,a.age);
   // The landing dust must not replay when the independent idle clip loops.
   if(a.id==='land'){
    WeightFX.draw(e,'stomp',a.age,236,424,1.17);
    WeightFX.draw(e,'stomp',(a.t-13.6)/16,317,420,.59);
   }
   if(a.id==='exit')WeightFX.draw(e,'stomp',a.age,246,424,.86);
   if(cfg.soldiers!==false&&cfg.hud===true)counter(r);
  }
  if(cfg.soldiers!==false)actors.draw(c,t,a.impact);
  c.drawImage(effects,-130,0);
  const shift=cast&&cfg.shake!==false;
  const dx=shift?a.shockX:0,dy=shift?a.shockY:0;
  // Hold the plate at the sub-four-pixel margins on a camera impulse.
  if(dx||dy)post.drawImage(plate,0,0);
  post.drawImage(world,dx,dy);
  if(cfg.hud===true)hud.draw(post,t);
  return r;
 }
 return {scene,sprite,plate,effects,world,render};
}
if(typeof module!=='undefined')module.exports=makeStage;
