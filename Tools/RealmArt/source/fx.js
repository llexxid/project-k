// All positions are absolute logical pixels. No persistent particle state.
(() => {
  'use strict';
  const {sin, cos, sqrt, floor, round, max, min, abs, PI} = Math;
  const TAU = PI * 2;
  const fire = ['#cd3022', '#f75311', '#ff8a14', '#ffbf23', '#ffea68', '#fffad6'];
  const gold = ['#ce5823', '#fa9825', '#ffcb41', '#ffea7c', '#fff7bf', '#fffef1'];
  const dust = ['#975540', '#b96a47', '#d78a53', '#eca965', '#ffd896'];
  const clamp = u => max(0, min(1, u));
  const fract = u => u - floor(u);
  const hash = n => fract(sin(n * 65.871 + 17.58) * 43281.849);

  // Rasterize opaque or translucent bands without subpixel edge smoothing.
  function oval(c, x, y, w, h, color, opacity = 1) {
    if (w < .45 || h < .45 || opacity <= 0) return;
    const a = c.globalAlpha;
    c.globalAlpha = a * opacity;
    c.fillStyle = color;
    for (let k = Math.ceil(y - h); k <= y + h; k++) {
      const v = (k-y) / h, radius = w * sqrt(max(0, 1-v*v));
      const l = round(x-radius);
      c.fillRect(l, k, round(x+radius)-l+1, 1);
    }
    c.globalAlpha = a;
  }

  // Tapered pixel brush from the narrow end to the wide end.
  function spike(c, x, y, ex, ey, width, color) {
    if (width < .25) return;
    const n = max(1, Math.ceil(max(abs(ex-x), abs(ey-y))));
    c.fillStyle = color;
    for (let i=0; i<=n; i++) {
      const u = i/n, r = floor(width*u);
      c.fillRect(round(x+(ex-x)*u)-r, round(y+(ey-y)*u)-r, r*2+1, r*2+1);
    }
  }
  function star(c,x,y,r,p) {
    for(let i=0; i<8; i++) {
      const a=i*PI/4, l=r*(i%2 ? .42 : 1);
      spike(c,x+l*cos(a),y+l*sin(a),x,y,r*.105,p[4]);
    }
    oval(c,x,y,r*.18,r*.18,p[5]);
  }

  // Continuous lava jet. Evaluate moving ridges along the axis and draw
  // same-colour runs together so intermediate pixels never become translucent.
  function jet(c,x,y,tx,ty,t) {
    const len = Math.hypot(tx-x, ty-y);
    if (len < 1) return;
    const ux = (tx-x)/len, uy = (ty-y)/len;
    const end = min(1,t/.16), start = max(0,(t-1.28)/.16);
    if (start >= end) return;
    const left = floor(min(x,tx))-29, right = round(max(x,tx))+29;
    const top = floor(min(y,ty))-29, bottom = round(max(y,ty))+29;
    for(let j=top; j<=bottom; j++) {
      let prev=-1, from=left;
      for(let i=left; i<=right; i++) {
        const d=(i-x)*ux+(j-y)*uy, u=d/len;
        let band=-1;
        if (i<right && d >= start*len-3 && d <= end*len+5) {
          const v=(i-x)*uy-(j-y)*ux;
          const wave=d-t*187, w2=d-t*265;
          const bend=(1+u)*(sin(wave*.11)+.7*sin(w2*.21));
          const q=v-bend, side=q>0 ? 1 : -1;
          const phase=wave+side*(10+abs(q)*.88);
          const radius=(6.5+u*13.8)*(1+.15*sin(phase*.23)+.085*cos(phase*.49)+.08*sin(w2*.13));
          const a=clamp((d-start*len+4)/9)*clamp((end*len-d+6)/13);
          const edge=abs(q)/(radius*sqrt(a)+.05);
          const value=1-edge + .078*sin(.44*w2+.50*q)+.043*cos(.87*phase);
          if(value>0) {
            band=value<.10 ? 0 : value<.29 ? 1 : value<.48 ? 2 : value<.65 ? 3 : value<.79 ? 4 : 5;
          }
        }
        if (band!==prev) {
          if (prev>=0) {
            c.fillStyle=fire[prev];
            c.fillRect(from,j,i-from,1);
          }
          from=i;
          prev=band;
        }
      }
    }
    // Fragments torn from both flanks of the jet.
    for(let i=0;i<23;i++) {
      const u = fract(hash(i+70)+t*(1.47+hash(i)*.9));
      if (u<start || u>end) continue;
      const side = i%2 ? 1 : -1;
      const v = side*(7 + 16*u + 3*sin(TAU*u+i)+hash(4+i)*7);
      const px = x+ux*u*len+uy*v, py=y+uy*u*len-ux*v;
      const r = (1+hash(i+20)*3.8)*(.55+.65*u)*clamp((1-u)*6);
      if (py>ty+3 || r<.42) continue;
      spike(c, px-ux*r*3, py-uy*r*3,px,py,r,fire[1]);
      oval(c,px,py,r*.82,r,fire[2]);
      oval(c,px+ux*r*.5,py+uy*r*.5,r*.48,r*.6,fire[4]);
    }
  }
  function blaze(c,x,y,s) {
    const life=clamp((1.49-s)/.30);
    const r=(.7+.30*sin(min(1,s/.32)*PI)+.06*cos(s*26))*life;
    oval(c,x,y+3,51*r,12*r,fire[1],.21);
    oval(c,x,y,46*r,9*r,fire[2],.50);
    oval(c,x,y,38*r,7*r,fire[4]);
    // Bulges rise in staggered waves. The hot centre is a separate pass.
    for(let layer=0;layer<4;layer++) {
      for(let i=0;i<12;i++) {
        const f=fract(s*(1.9+hash(i+22)*.8)+hash(i+18));
        const side=i%2 ? -1 : 1;
        const spread=(.12+.88*hash(i+82))*side;
        const px=x+spread*(20+26*f)*r, py=y-r*(2+f*(20+17*hash(i+62)));
        const rad=(14+hash(i+94)*6)*r*sqrt(1-f)*clamp(s*13+.3);
        const rx=rad*(1-.21*layer);
        const by=py+layer*rad*.18;
        const color=fire[layer+(layer>=2 ? 1 : 0)];
        spike(c,px+rx*(spread*1.8+.46*sin(f*7+i)),by-rx*2.1,px,by,rx*.69,color);
        oval(c,px,by,rx,rx*.9,color);
      }
    }
    oval(c,x,y-5*r,30*r,10*r,fire[4]);
    oval(c,x,y-5*r,19*r,6*r,fire[5]);
    // A fan of backlit tongues curling away from the contact point.
    for(let i=0;i<8;i++) {
      const f=fract(s*2.19+i*.36);
      const sign=i%2 ? 1 : -1;
      const h=(12+hash(i+13)*17)*sin(PI*f)*r*clamp(s*14);
      const base=x+sign*(22+26*f+hash(i+20)*12)*r;
      for(let j=0;j<h;j++) {
        const k=j/h;
        const curl=k*(16+7*sin(k*6-f*4+i))*r;
        const center=round(base+sign*curl);
        const w=(1-k)*(.42*h)*(1+.13*sin(k*11));
        for(let layer=0;layer<4;layer++) {
          const width=round(w*(1-.18*layer)-layer*.84);
          if(width<0) break;
          c.fillStyle=fire[[0,1,2,4][layer]];
          c.fillRect(center-width,round(y-j),width*2+1,1);
        }
      }
    }
    // Bright debris leaves the floor ballistically, with cooler tails.
    for (let i=0;i<32;i++) {
      const speed = 1.6+hash(i)*1.2, f=fract(s*speed+hash(i+143));
      if(f>s*speed || s-f/speed>1.12) continue;
      const vx=(i%2 ? -1 : 1)*(38+hash(i+43)*55), vy=65+hash(i+18)*90;
      const px=x+vx*f, py=y-vy*f+99*f*f;
      const radius=(1-f)*(1.4+hash(i+933)*3.1)*life;
      if(py>y+6) continue;
      spike(c,px-vx*.06,py+(vy-198*f)*.06,px,py,radius,fire[1]);
      oval(c,px,py,radius*.75,radius*.84,fire[4]);
    }
  }
  function breath(c,x,y,tx,ty,t) {
    if (!(t>=0 && t<1.65)) return;
    c.save();
    if(t<1.44) {
      const r=(1+.13*cos(39*t))*clamp((1.37-t)*10);
      oval(c,x,y,19*r,16*r,fire[2],.14);
      oval(c,x,y,11*r,10*r,fire[3],.39);
      oval(c,x,y,7*r,7*r,fire[4]);
      oval(c,x,y,4*r,4*r,fire[5]);
    }
    if(t>=.16) blaze(c,tx,ty,t-.16);
    jet(c,x,y,tx,ty,t);
    if(t>=.16 && t<.43) star(c,tx,ty-7,33*(1-(t-.16)/.27),fire);
    c.restore();
  }

  function slash(c,x,y,dx,dy,t) {
    if (!(t>=0 && t<.50)) return;
    c.save();
    const ax=dx-x, ay=dy-y, len=Math.hypot(ax,ay)||1;
    const nx=-ay/len, ny=ax/len;
    // Each talon fans out slightly, bends into the strike and then narrows.
    const tail=clamp((t-.12)/.26), head=clamp((t+.024)/.19);
    for(let blade=-1; blade<=1; blade++) {
      const gap=blade*10;
      const size=blade===0 ? 3.9 : 3.2;
      for(let layer=0;layer<4;layer++) {
        if(head<=tail) continue;
        c.fillStyle=gold[[0,1,3,5][layer]];
        const count=Math.ceil((len+60)*1.7);
        for(let k=0; k<=count; k++) {
          const u=tail+(head-tail)*k/count;
          const off=gap*(.75+.5*u)-.74*len*u*(1-u);
          const v=u+blade*.035;
          const px=x+ax*v+nx*off, py=y+ay*v+ny*off;
          const r=size*sqrt(max(0,sin(PI*k/count)))*clamp((.39-t)*5);
          if (r<layer*.70) continue;
          const a=floor(r-layer*.70);
          c.fillRect(round(px)-a,round(py)-a,2*a+1,2*a+1);
        }
      }
    }
    const s=t-.155;
    if(s>=0) {
      const q=clamp(s/.345);
      for(let i=0;i<21;i++) {
        const angle=TAU*(i+hash(i)*.55)/21;
        const r=(.18+.82*(1-(1-q)**2))*(18+hash(i+34)*32);
        const vx=cos(angle), vy=sin(angle)*.72;
        const px=dx+vx*r, py=dy+vy*r+14*q*q;
        const size=(1-q)*(1.6+hash(i+8)*2.1);
        spike(c,px-vx*size*5,py-vy*size*5,px,py,size,gold[1]);
        spike(c,px-vx*size*3,py-vy*size*3,px,py,size*.65,gold[4]);
      }
      const a=clamp(1-q*1.75);
      oval(c,dx,dy,21*a,19*a,gold[2],.4);
      star(c,dx,dy,31*a,gold);
    }
    c.restore();
  }

  function land(c,x,y,t) {
    if (!(t>=0 && t<.70)) return;
    const u=t/.70, e=1-(1-u)**3;
    const alpha=c.globalAlpha;
    c.save();
    const r=clamp((1-u)*1.7);
    oval(c,x,y+1,17+38*e,4+3*e,dust[0],r*.47);
    // Receding, broken shock wave on the ground plane.
    if(t<.32) {
      for(let side=-1;side<=1;side+=2) {
        for(let n=0;n<15;n++) {
          const k=n/14;
          const width=(1-t/.32)*(2.2-1.8*k);
          const px=x+side*(17+43*e)*cos(1.19*k);
          const py=y+(5+5*e)*sin(1.19*k);
          oval(c,px,py,width*2,width*.76,dust[4],.9);
        }
      }
    }
    const puffs=[];
    for (let i=0;i<21;i++) {
      const sign=i%2?1:-1;
      const life=clamp((u-hash(i+64)*.08)/(1-hash(i+71)*.29));
      const w=(1-life**2)*(.48+.52*min(1,life*6))*(4+hash(i+37)*8);
      const px=x+sign*(9+(1-(1-life)**2)*(11+hash(i+31)*28));
      const py=y+hash(i+67)*4-life*(3+19*hash(i+76));
      puffs.push({px,py,w,sign});
    }
    c.globalAlpha=alpha*clamp(1.15-u);
    for(const {px,py,w} of puffs) oval(c,px,py,w*1.24,w*.65,dust[1]);
    for(const {px,py,w,sign} of puffs) oval(c,px+sign*w*.17,py-w*.25,w,w*.78,dust[2]);
    for(const {px,py,w,sign} of puffs) oval(c,px+sign*w*.29,py-w*.51,w*.81,w*.48,dust[3]);
    for(const {px,py,w,sign} of puffs) oval(c,px+sign*w*.49,py-w*.76,w*.38,w*.17,dust[4]);
    c.globalAlpha=alpha;
    for(let i=0;i<26;i++) {
      const sign=i%2?1:-1;
      const flight=u/(.41+hash(i+52)*.59);
      if(flight>=1) continue;
      const px=x+sign*(10+flight*(20+hash(i+77)*40));
      const py=y-4*flight*(1-flight)*(6+hash(i+27)*27);
      const w=(1+hash(i+109)*2.8)*(1-flight*.55);
      oval(c,px,py,w,w*.86,dust[0]);
      oval(c,px-.4*w,py-.4*w,w*.63,w*.51,dust[2+i%3]);
    }
    c.restore();
  }

  function roar(c,x,y,t) {
    if (!(t>=0 && t<.75)) return;
    c.save();
    const alpha=c.globalAlpha;
    for(let ring=0;ring<3;ring++) {
      const u=(t-ring*.16)/.43;
      if(u<0 || u>=1) continue;
      const radius=9+65*u;
      const width=2.35*(1-.55*u);
      const opacity=(1-u)*.62;
      // Each row is drawn once even on transparent sprite sheets.
      for(let j=-floor(radius*.70);j<=radius*.82;j++) {
        const k=j/radius;
        const a=width*(1-abs(k-.06)*1.27);
        if(a<.25) continue;
        const px=round(x-radius*sqrt(1-k*k));
        const py=round(y+j+radius*.08);
        c.globalAlpha=alpha*opacity;
        c.fillStyle='#fff6da';
        c.fillRect(px,py,max(1,round(a)),1);
        c.globalAlpha=alpha*opacity*.46;
        c.fillStyle='#dce8ff';
        c.fillRect(px+max(1,round(a)),py,round(a*1.6),1);
      }
      c.globalAlpha=alpha*opacity*.85;
      for(let n=0;n<7;n++) {
        const angle=(hash(n+ring*17)-.40)*1.40;
        const d=radius*(.56+.43*hash(n+32));
        const px=x-d*cos(angle), py=y+d*sin(angle);
        const l=min(10,radius*.27);
        spike(c,px+l*cos(angle),py-l*sin(angle),px,py,1.32*(1-u),'#fff4da');
      }
    }
    c.restore();
  }

  window.AshFX = { breath, slash, land, roar };
})();
