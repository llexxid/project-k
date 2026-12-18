// Durations match the first study. Curves are authored in sixteenths of a second
// and evaluated at 32 fps. A Hermite slope is shared across consecutive keys.
const AshMotions=(()=>{
 const {PI,sin,cos,min,max,round}=Math,FPS=32;
 const clips=[
 ['land','강림',48,'날개로 바람을 누른 뒤 앞발과 가슴이 차례로 내려앉습니다.'],
 ['idle','숨 고르기',64,'숨을 들이마시며 날개를 높였다가 한 번 크게 내려칩니다.'],
 ['roar','포효',56,'앞발로 바닥을 짚고 몸통을 세운 뒤 턱을 들어 올립니다.'],
 ['slash','발톱 휩쓸기',48,'체중을 뒤로 옮겼다가 어깨부터 휘두릅니다. 타격 후 발톱으로 바닥을 짚습니다.'],
 ['breath','용의 숨결',88,'열기가 가슴에서 목으로 차오릅니다. 불을 내뿜으며 전열을 훑습니다.'],
 ['hit','피격',24,'턱에서 시작한 충격이 어깨와 날개 끝으로 전해집니다.'],
 ['exit','비상',56,'깊게 웅크린 뒤 바닥을 밀고 연속으로 날갯짓합니다.']
 ].map(([id,title,n,desc])=>({id,title,n,desc}));
 let total=0;for(let c of clips){c.start=total;total+=c.n}
 function curve(f,k){
  const end=k.length-2;
  if(f<=k[0])return k[1];if(f>=k[end])return k[end+1];
  let i=0;while(f>k[i+2])i+=2;
  function slope(j){
   if(j===0||j===end)return 0;
   const a=(k[j+1]-k[j-1])/(k[j]-k[j-2]),b=(k[j+3]-k[j+1])/(k[j+2]-k[j]);
   return a*b<=0?0:2*a*b/(a+b);
  }
  let dt=k[i+2]-k[i],t=(f-k[i])/dt;
  return k[i+1]+(k[i+3]-k[i+1])*t*t*(3-2*t)+t*(1-t)*dt*((1-t)*slope(i)-t*slope(i+2));
 }
 function sample(frame){
  const g=(frame%total+total)%total,clip=clips.find(c=>g<c.start+c.n);
  const {id,start,n}=clip,f=g-start,t=f/2,time=g/FPS;
  const k=(...keys)=>curve(t,keys);
  let x=0,y=0,hx=0,hy=0,pitch=0,head=0,mouth=0,heat=0,reach=0,lift=0,paw=0,air=0,flyX=0,flyY=0,impact=0,blink=false;
  let effect=null,age=-1,stroke,spread,whip,lean=0,grip=0,shockX=0,shockY=0,sweep=0;
  // kinematics of the shoulder. Positive drive is the power stroke.
  if(id==='land'){
    flyY=round(k(-3,-532,0,-451,5,-184,8,-94,10,-65,12.5,0));
    flyX=round(k(0,63,6,17,12.5,0));air=k(0,1,7,.83,10,.54,12.5,0);
    stroke=[0,.68,5,-.65,7,-.46,11,.98,13,.83,18,-.20,22,0];
    spread=[0,.16,7,1,12,.38,21,0];whip=[0,5,9,9,13,-8,19,0];
    x=k(0,2,8,6,14,-7,21,0);y=k(0,-3,8,-6,12.5,0,14.5,20,16,17,20,-2,24,0);
    pitch=k(0,-9,8,5,12,1,15,-9,20,2,24,0);
    hx=k(0,11,8,-6,15,-11,22,0);hy=k(0,0,8,-18,12,2,15.5,17,21,-5,24,0);
    head=k(0,-12,8,4,13,-5,16,-13,21,2,24,0);mouth=k(0,.42,8,.62,13,.13,17,.27,24,0);
    impact=k(12,0,13,.83,18,0);age=(t-12.5)/16;effect='land';
    shockY=k(12,0,13,-4,14.5,2,16,-1,18,0);
  }
  if(id==='idle'){
    const inhale=k(0,0,6,.63,12,1,16,.87,21,.12,26,.30,32,0);
    stroke=[0,0,4,.09,11,-.56,14,-.49,19,.92,21,.83,26,-.09,29,0];
    spread=[0,0,12,.96,20,.3,29,0];whip=[0,0,10,-7,19,5,26,0];
    x=k(0,0,11,4,19,-4,27,0);y=-8*inhale+k(10,0,15,3,19,-5,23,5,30,0);
    hx=k(0,0,9,-5,17,0,24,-4,32,0);hy=k(0,0,14,-11,20,-6,24,6,32,0);
    pitch=k(0,0,13,3,22,-2,30,0);head=k(0,0,14,6,24,-3,32,0);
    mouth=.27*inhale;heat=.55*inhale;blink=f===49||f===50||f===51;
  }
  if(id==='roar'){
    stroke=[0,0,5,.41,10,-.62,14,-.51,19,.71,24,0];
    spread=[0,0,6,-.15,12,1,17,.82,26,0];whip=[0,0,6,4,14,-11,21,2,24,0];
    const arch=k(0,0,5,-.32,8,.12,11,1,15,.96,20,.54,24,-.10,28,0);
    const rumble=sin(t*2.44)*k(8,0,11,1.5,17,1,20,0);
    x=10*arch;y=-11*arch;pitch=8*arch;hx=k(0,0,6,-5,11,2,18,-8,27,0);
    hy=k(0,0,6,10,12,-39,16,-37,24,2,28,0)+rumble;
    head=k(0,0,6,-5,11,33,15,31,23,0,25,-3,28,0)+rumble*.73;
    mouth=k(0,0,6,.03,10,1,16,1,22,.23,28,0);
    heat=k(0,0,7,.56,12,1,21,.32,28,0);
    effect='roar';age=(t-9.5)/16;impact=k(10,0,13,.49,20,0);
    shockX=rumble*.8;
  }
  if(id==='slash'){
    stroke=[0,0,6,-.47,9,-.42,12,.84,14,.76,18,-.2,21,0];
    spread=[0,0,8,.75,11,.22,14,-.24,21,0];whip=[0,0,7,5,12,-13,17,2,21,0];
    // Rotate the sternum first, then let the talons catch up. Hold contact
    // briefly before the paw bears weight and rolls back onto the floor.
    x=k(0,0,5,13,7.5,18,9,9,11,-31,12,-47,13.5,-48,16,-36,22,1,24,0);
    y=k(0,0,3,4,8,-12,10,-7,12,9,14,14,17,6,21,-2,24,0);
    pitch=k(0,0,8,8,10,4,12,-8,14,-9,20,1,24,0);
    hx=k(0,0,7,5,10,9,12,-1,15,-5,22,0);
    hy=k(0,0,8,-16,11,-23,13,-10,16,-3,23,0);
    head=k(0,0,8,11,10,8,13,-11,18,-4,24,0);mouth=k(0,0,8,.18,11,.88,14,.57,20,0);
    reach=k(0,0,4,12,7,29,8,26,9.5,1,11,-68,12,-99,13,-99,14.5,-97,16,-91,18,-56,22,0);
    lift=k(0,0,4,19,8.5,74,9.5,76,10.5,60,11.5,35,12.5,19,14,.5,16,0,19,17,22,0);
    paw=k(0,0,6,38,9,52,11,18,12,1,13,-14,15,0,19,-8,22,0);
    lean=k(0,0,7,5,10,-15,12,-32,13.5,-31,18,-10,22,0);
    grip=k(0,0,10,0,12,1,14,.65,17,0);
    effect='slash';age=(t-10.5)/16;impact=k(12,0,13,1,14.5,.89,19,0);
    shockX=k(12,0,13,4,14,-2,15.5,1,17,0);shockY=k(12,0,13,-2,14,1,16,0);
  }
  if(id==='breath'){
    stroke=[0,0,4,.22,10,-.46,13,.75,16,.31,22,.13,29,-.29,34,.44,40,0];
    spread=[0,0,10,.98,14,.37,23,.54,31,.83,38,.1,42,0];
    whip=[0,0,9,6,14,-11,22,-1,31,-5,37,3,41,0];
    const charge=k(0,0,3,-.11,9,1,11,.91,13.5,0);
    const blow=k(10,0,13,1,16,.74,24,.87,32,1,35,.8,41,0);
    const recoil=k(12,0,14.5,1,18,0,31,0,33,.4,35,0);
    const pulse=blow*sin(t*1.5),aim=k(12,0,18,1,27,-1,33,.22,40,0);
    x=12*charge-17*blow+9*recoil;y=-10*charge+8*blow-5*recoil;
    pitch=6*charge-5*blow+1.6*aim;
    hx=10*charge-10*blow+8*recoil;hy=-31*charge-5*blow-5*aim+pulse;
    head=19*charge-12*blow+7*aim+2*recoil+pulse*.6;
    mouth=k(0,0,6,.20,10,.51,12,1,33,1,35,.81,39,.13,43,0);
    heat=k(0,0,6,.51,10,1,30,.9,35,.63,42,0);
    effect='breath';age=(t-12)/16;impact=k(13,0,15,1,18,.62,32,.9,36,0);
    sweep=k(12,63,19,26,29,70,35,47);shockY=k(13,0,14,-3,15.5,1,17,0);
  }
  if(id==='hit'){
    stroke=[0,0,2,.41,5,-.28,9,0];spread=[0,0,3,-.44,9,0];whip=[0,0,3,4,6,-4,9,0];
    const a=k(0,0,2.5,1,4,.89,9,-.08,12,0);
    x=12*a;hx=k(0,0,1.5,13,4,7,10,0);hy=-9*a;head=10*a;pitch=4*a;mouth=.45*a;blink=f>0&&f<8;heat=.6*a;
  }
  if(id==='exit'){
    stroke=[0,0,3,.29,7,-.69,8,-.6,12,1,14,.85,18,-.62,20,-.54,24,1,28,.56];
    spread=[0,0,7,1,13,.37,19,1,24,.51,28,.14];whip=[0,0,7,-6,13,9,21,8,26,2];
    const coil=k(0,0,3,.36,7,1,9,.85,11,0);air=k(9,0,13,.85,16,1);
    flyY=round(k(10,0,11,-11,13,-83,16,-146,19,-171,20,-184,23,-289,26,-459,29,-544));
    flyX=round(k(10,0,16,18,21,36,28,116));
    y=18*coil-6*air;pitch=-8*coil+9*air;hx=-4*coil+14*air;hy=14*coil-31*air;head=-8*coil+17*air;
    effect='land';age=(t-10)/16;impact=k(9,0,11,.41,18,0);shockY=k(9,0,10,2,11,-1,13,0);
  }
  function wing(delay){
    const drive=curve(t-delay,stroke),elbow=curve(t-delay-.68,stroke),wrist=curve(t-delay-1.44,stroke);
    const tip=curve(t-delay-2.58,stroke),open=curve(t-delay-.4,spread);
    return {drive,elbow,wrist,tip,open};
  }
  const left=wing(.78),right=wing(0),angles=Array.from({length:10},(_,i)=>5+curve(t-i*.41,whip)+air*(5+i*.18));
  return {g,clip,id,f,t,time,x,y,hx,hy,pitch,head,mouth,heat,left,right,angles,reach,lift,paw,lean,grip,air,flyX,flyY,impact,blink,effect,age,sweep,shockX:round(shockX),shockY:round(shockY)};
 }
 return {sample,clips,total,FPS};
})();
if(typeof module!=='undefined')module.exports=AshMotions;
