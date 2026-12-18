// Additional foreground and sky details for the 360 x 640 ruins plate.
// Everything is addressed on a 192 frame cycle. No retained canvas or particle state.
(() => {
  'use strict';
  const {sin,cos,floor,round,PI,abs,max,min}=Math;
  const TAU=2*PI;
  const mod=(x,m)=>((x%m)+m)%m;
  const colors={
    k:'#191a1b',d:'#30271f',s:'#4c3a2a',u:'#71523b',r:'#95693d',
    b:'#b1834d',a:'#ce9b53',l:'#f8af76',q:'#633640',c:'#8b4940',
    o:'#b66639',g:'#e68b38',h:'#ffbe56',i:'#ffe698',
    n:'#132634',p:'#203b51',z:'#275b7a',v:'#6598ae'
  };

  // One half of each relief, starting at its outer edge. Recessed right stone
  // and metal faces are one shade darker, catching the sunset from the left.
  const shade={i:'h',h:'g',g:'o',o:'c',c:'q',l:'a',a:'b',b:'r',r:'u',u:'s',s:'d'};
  function relief(rows) {
    const runs=[];
    rows.forEach((half,y)=>{
      const full=half+half.slice(0,-1).split('').reverse().map(v=>shade[v]||v).join('');
      let x=0;
      while(x<full.length) {
        const start=x, key=full[x++];
        while(x<full.length && full[x]===key) x++;
        if(colors[key]) runs.push([start-half.length+1,y,x-start,colors[key]]);
      }
    });
    return {runs, height:rows.length};
  }
  function stamp(ctx,sprite,x,y) {
    for(const [dx,dy,w,color] of sprite.runs) {
      ctx.fillStyle=color;
      ctx.fillRect(x+dx,y+dy,w,1);
    }
  }

  const lily=relief([
    '........n','.......nh','.......nh','......nhg','......nig',
    '..nn..nhg','.nhhn.nhg','nhgohnngh','ngpnnhnoh',
    'non..nhng','.nn..nogo','....nhiii','....ncoog',
    '...nngngh','..nhgnohh','..non.nhg','...n..nhg','.......ng','........n'
  ]);
  function standards(ctx) {
    // Cover the old lozenge only. Leave the blue fabric folds and the edge trim visible.
    const widths=[1,2,2,3,4,5,6,6,6,6,6,6,6,5,4,4,3,3,2,1];
    widths.forEach((r,i)=>{
      ctx.fillStyle=i<10?'#235675':'#214f6b';
      ctx.fillRect(34-r,196+i,2*r+1,1);
    });
    stamp(ctx,lily,34,195);
    stamp(ctx,lily,319,558);
  }

  const foot=relief([
    '....kkkkkkkkk',
    '...klallalaaa',
    '..klllaabaaaa',
    '..krruussuusd',
    '.klabrursrrrr',
    '.kabrurssrrur',
    '.kbrursdkussu',
    '.krrussdksusd',
    '.kdsddddkddds',
    'krrurruskusru',
    'kuussssukssdu',
    'kkkkkkkkkkkkk'
  ]);
  const shaft=relief([
    '...kkkkkkkk',
    '..khhhgoggh',
    '..koocqqqqc',
    '...kksddddd',
    '....karugnh',
    '....kbrsohv',
    '....krrsgnz',
    '....krusogv',
    '....kuusnho',
    '....kuskdcs',
    '...kkkkkddd',
    '..kghogooog',
    '..kcoqccqqc',
    '...kkkkkkkk'
  ]);
  const cup=relief([
    '.k...........',
    'kgk..........',
    'kho.........h',
    'kogkhhihhhhhh',
    '.kgohgogooogh',
    '..kccccqqqcco',
    '...khcohqoogh',
    '...ksoqgqooog',
    '....kdccqqcog',
    '.....kkkddddk',
    '......kghhhhg',
    '......kcqccqo',
    '.......kkkkkk'
  ]);
  function glow(ctx,x,y,r,g,b,radius,power){
    const gradient=ctx.createRadialGradient(x,y,0,x,y,radius);
    gradient.addColorStop(0,'rgba('+r+','+g+','+b+','+power+')');
    gradient.addColorStop(.52,'rgba('+r+','+g+','+b+','+(power*.33)+')');
    gradient.addColorStop(1,'rgba('+r+','+g+','+b+',0)');
    ctx.fillStyle=gradient;
    ctx.fillRect(x-radius,y-radius,radius*2,radius*2);
  }
  function pixel(c,x,y,color,w=1,h=1){
    c.fillStyle=color;
    c.fillRect(round(x),round(y),w,h);
  }

  // Shape each flame in pixel scanlines. Offset the side tongues and the
  // central wick so their edges separate, curl and rejoin over the coals.
  function flame(c,x,y,phase) {
    const lean=1.5*sin(phase*3)+.85*cos(phase*5);
    const height=16+round(2.5*sin(phase*4)+1.5*sin(phase*7));
    const tongues=[
      [-5,3.2,9+round(2*sin(phase*5)),.5,-1.7],
      [4,3.5,11+round(2*cos(phase*3)),2.4,1.5],
      [0,5.5,height,0,.3]
    ];
    const fire=['#c5341c','#f65616','#ff9116','#ffcf2d','#fff487','#fffee3'];
    for(let i=0;i<6;i++) {
      const shrink=[0,1,2.7,4.6,7.4,10.6][i];
      for(const [center,wide,high,offset,bend] of tongues){
        const length=high-shrink;
        if(length<2 || (i===5 && center))continue;
        for(let k=0;k<length;k++) {
          const u=k/length,v=k/high;
          const cx=x+center+v*(lean+bend)+1.6*v*sin(phase*4+offset-6*v)+.45*sin(phase*2+offset+v*8);
          const radius=(1-u)*(.93+.25*sin(u*5+phase*3+offset))*wide*(1-i*.13);
          const left=round(cx-radius),right=round(cx+radius);
          if(k>2 && radius<.39 && left!==right) continue;
          pixel(c,left,y-k,fire[i],right-left+1);
        }
      }
    }
  }

  function brazier(c,x,y,f,right) {
    const phase=(f+(right?13:0))*TAU/48;
    const energy=.85+.1*sin(phase*4)+.05*sin(phase*7);
    const baseY=y-foot.height+1;
    const columnY=baseY-shaft.height+2;
    const rimY=columnY-cup.height+2;
    const fireY=rimY+2;
    c.fillStyle='rgba(35,20,43,.36)';
    c.fillRect(x-14,y-2,32,4);
    c.fillRect(x-11,y+2,25,1);
    c.fillRect(x-8,y-5,27,3);
    glow(c,x,fireY-4,255,92,11,33,energy*.43);
    stamp(c,foot,x,baseY);
    stamp(c,shaft,x,columnY);
    pixel(c,x-7,baseY+2,'#ffbd7f',3);
    pixel(c,x-5,baseY+5,'#72444f',2);
    pixel(c,x+6,baseY+7,'#332537',2);
    pixel(c,x+7,baseY+6,'#332537');
    pixel(c,x-2,columnY+1,'#ffe6a2',4);
    pixel(c,x-7,rimY+2,'#8e352c',15);
    flame(c,x,fireY,phase);
    stamp(c,cup,x,rimY);
    pixel(c,x-7,rimY+3,'#fff48a',15);
    pixel(c,x-4,rimY+4,'#ffc048',9);
    pixel(c,x,rimY+6,'#ffe68c');
    glow(c,x,fireY-3,255,173,27,16,.29*energy);
    for(let i=0;i<6;i++) {
      const cycle=i%2?24:32, age=mod(f+i*11+(right?7:0),cycle)/cycle;
      const px=x+(i%3-1)*4+5*age+sin(phase*2+i+age*6)*(1+age*2);
      const py=fireY-6-age*(16+i*2);
      if(age>.89 || (age>.69 && (i+f)%3===0))continue;
      pixel(c,px,py,age<.23?'#ffea79':age<.6?'#ff9e2c':'#ec5621',1,age<.36?2:1);
    }
  }

  const stars=[[63,22],[91,35],[125,22],[176,84],[205,20],[221,75],[252,65],[267,28],[296,42],[318,26],[337,17],[283,57],[108,129]];
  function sky(c,f) {
    const original=c.globalAlpha;
    stars.forEach(([x,y],i)=>{
      const d=abs(mod(f+53*i,96)-48);
      if(d>18)return;
      const power=1-d/18;
      c.globalAlpha=original*power*.9;
      if(d<7 && (i%3===0 || i===8)){
        c.globalAlpha=original*power*.52;
        pixel(c,x-2,y,'#ffd9d2',5);
        pixel(c,x,y-2,'#e4d8ff',1,5);
        c.globalAlpha=original*power;
      }
      pixel(c,x,y,'#fffafa');
    });
    for(let i=0;i<17;i++){
      const u=mod(f+47*i,192)/192;
      const x=mod(i*149+58*u+9*sin(u*TAU*2+i),360);
      const y=125+mod(i*103,306)+82*u+3*cos(TAU*3*u+i*5);
      c.globalAlpha=original*sin(PI*u)*(.37+.18*cos(TAU*u*6+i));
      pixel(c,x,y,i%3===0?'#ffc89a':i%3===1?'#f3d9bf':'#362741',i%4===0?2:1);
    }
    c.globalAlpha=original;
  }
  function draw(ctx,t=0) {
    const f=mod(floor(t*16+1e-8),192);
    ctx.save();
    ctx.imageSmoothingEnabled=false;
    sky(ctx,f);
    standards(ctx);
    brazier(ctx,20,354,f,false);
    brazier(ctx,334,521,f,true);
    ctx.restore();
  }
  window.AshScenery={draw};
})();
