// Foot-level dust, shale and sparks in the 360 × 640 battle view.
// Sample by elapsed seconds. Each burst starts at the first contact point.
(() => {
  'use strict';
  const {abs, sin, sqrt, min, max, round, floor, PI} = Math;
  const clamp = x => min(1, max(0, x));
  const out = u => u * (2 - u);
  const hash = i => { const n = 7519.843 * sin(i * 37.15 + 119); return n - floor(n); };
  const earth = ['#6e4050','#975540','#b96a47','#d78a53','#eca965','#ffd896'];
  const hot = ['#854333','#ce5823','#fa9825','#ffcb41','#ffea7c','#fff7bf'];
  function draw(c, event, t, x, y, power = 1) {
    if (!(t >= 0 && t < .9 && power > 0)) return;
    if (event !== 'wing' && event !== 'stomp' && event !== 'rake') return;
    const p = min(power, 1.5), size = sqrt(p), alpha = c.globalAlpha * min(1,p);
    const ink = event === 'rake' ? hot : earth;
    const previousFill = c.fillStyle, previousAlpha = c.globalAlpha;
    function row(px, py, width, color, opacity) {
      if (opacity < .025 || width < .5) return;
      c.globalAlpha = alpha * min(1,opacity);
      c.fillStyle = ink[color];
      c.fillRect(round(px), round(py), round(width), 1);
    }
    // Each row is a distinct ledge. Light hits the upper left facet.
    function chip(px, py, w, a) {
      w = round(w);
      if (w < 1) return;
      if (w === 1) { row(px,py,1,4,a); return; }
      const l = round(px - w/2);
      row(l,py,w,0,a);
      row(l,py-1,w,2,a);
      if (w > 3) row(l+1,py-2,w-2,4,a);
      row(l,py-1,max(1,w*.4),5,a);
    }
    if (event === 'wing') {
      // Split the downwash. Long horizontal grain trails lead a softer curling rim.
      for (let side of [-1,1]) {
        const shift = side === 1 ? 53 : 0;
        for (let i=0;i<7;i++) {
          const n = shift+i, u = (t-hash(n)*.16)/(.5+.20*hash(n+11));
          if (u<=0 || u>=1) continue;
          const a = sin(PI*u)**.68;
          const front = 16 + out(u)*(86+58*hash(n+6));
          const span = 7+37*a*hash(n+21);
          const z = -5+16*hash(n+37);
          const h = (3+5*hash(n+16))*a;
          for (let j=0;j<=span;j++) {
            const v = j/span, lift = h*(1-v)**2;
            const px = x+side*(front-j)*size, py = y+z-lift*size;
            row(px,py,1,4,.78*a*(1-v*v));
            if (j<span*.46) row(px,py+1,1,3,.37*a);
          }
          const w = (3+4*hash(n+30))*a*size;
          const tip = x+side*front*size, py = y+z-h*size;
          row(tip-w,py,2*w,4,.55*a);
          row(tip+side*w*.22-w*.7,py-1,w*1.4,5,.84*a);
          row(tip+side*w*.35-w*.31,py-2,w*.62,5,.54*a);
        }
        for (let i=0;i<26;i++) {
          const n=i+shift, u=(t-hash(n+91)*.14)/(.42+.32*hash(n+211));
          if (u<=0 || u>=1) continue;
          const a = sin(PI*u)**.66;
          const d = size*(9+out(u)*(62+85*hash(n+7)));
          const z = 14*hash(n+88)-4;
          const lift = 4*u*(1-u)*(5+17*hash(n+62))*size;
          const px=x+side*d,py=y+z-lift;
          const span = 1+(1-u)**2*12*hash(n+93);
          row(px-(side>0?span:0),py,span,4,.56*a);
          row(px,py,1+hash(n+42),i%3?5:2,a);
        }
      }
    }
    if (event === 'stomp') {
      // Follow a ground-plane ellipse with broken inner and outer pressure fronts.
      for (let k=0;k<2;k++) {
        const u = (t-k*.046)/(.36+.08*k);
        if (u<0 || u>=1) continue;
        const a=(1-u)**.69, r=size*(10+(70-13*k)*out(u));
        for (let i=-floor(r);i<=r;i++) {
          const d = i/r, h = sqrt(max(0,1-d*d));
          const rise = (.16*r+1)*h;
          const w = .6+.4*abs(d), z = sin(.25*i+6*k)+sin(.59*i-6*u);
          if (z < -.32 && abs(d)<.82) continue;
          row(x+i,y-rise,1,4,.5*a*w);
          row(x+i,y+rise,1,k?3:5,.95*a*w);
          if (!k) row(x+i,y+rise+1,1,3,.72*a*w);
          if (abs(d)>.93 && !k) row(x+i,y+rise-1,1,5,.8*a);
        }
      }
      // A brief hard lip along the leading edge at impact, bright then falling to shade.
      if (t < .245) {
        const u=t/.245, w=(13+53*out(u))*size, a=(1-u)**.8;
        for(let side of [-1,1]) {
          for(let i=0;i<w*.83;i++) {
            const v=i/w, r=2+floor(3*size*(1-v)*(1-u));
            const px=x+side*(w-i), py=y+(3+7*u)*sqrt(v*(2-v));
            row(px, py+1, 1, 1, a*.78);
            for(let j=0;j<r;j++) row(px,py-j,1,j===r-1?5:4,a*(1-v*.78));
          }
        }
      }
      for (let i=0;i<18;i++) {
        const side=i%2?1:-1, u=(t-.048*hash(i+20))/(.32+.31*hash(i+49));
        if (u<=0 || u>=1) continue;
        const a = clamp((1-u)*1.7), d = 8+out(u)*(26+36*hash(i+12));
        const px = x+side*d*size, py = y+hash(i+73)*9-2-u*u*14*size;
        const w = size*(5+hash(i+31)*7)*(1-u*u)*clamp(u*7);
        const h = w*(.30+.49*hash(i+53));
        for(let j=0;j<=h;j++) {
          const f=j/h, r=w*sqrt(1-f*f);
          row(px-r,py-j,2*r,j===floor(h)?5:f>.57?4:f>.25?3:2,.82*a);
        }
      }
      // Free flight, one smaller bounce, then a stationary stone with a short fade.
      for (let i=0;i<13;i++) {
        const sign=i%2?1:-1, dt=t-.056*hash(i+40);
        const flight=.27+.24*hash(i+24), u=dt/flight;
        if (u<=0 || u>=1.67) continue;
        const land=30+50*hash(i+4), pitch=13+24*hash(i+15);
        const distance=land*(u<1?u:1+.42*min(u-1,.32));
        const v=clamp((u-1)/.32);
        const bounce=u<1?4*u*(1-u):.43*v*(1-v);
        const px=x+(8+distance)*sign*size, py=y+hash(i)*14-5;
        const h=pitch*bounce*size, a=clamp((1.67-u)*3.8), w=(1.7+3.4*hash(i+58))*size;
        row(px-w*.6,py+1,1.2*w,0,a*(.23+.4/(h+1)));
        chip(px,py-h,w,a);
      }
    }
    if (event === 'rake') {
      // Talons rake toward screen left. Three fresh grooves cool independently.
      for (let i=-1;i<=1;i++) {
        const dt=t-.018*(i+1);
        if(dt<0 || dt>=.64) continue;
        const sweep=out(clamp(dt/.17)), len=(62-6*i*i)*size;
        const z=y+i*5, left=x+i*3;
        for(let j=0;j<=len*sweep;j++) {
          const u=j/len, age=dt-.17*(1-sqrt(1-u));
          const px=left-j, py=z+u*(4+i)+3*u*(1-u);
          const fade=clamp((.49-age)*3)*min(1,(.16+sin(PI*u))*1.7);
          row(px,py+1,1,0,.75*fade);
          row(px,py,1,age<.05?5:age<.13?3:age<.25?2:1,fade);
          if (age<.08) row(px,py-1,1,2,.82*fade);
        }
        for(let j=0;j<8;j++) {
          const s=j+10*(i+1), at=.015+.137*hash(s);
          const u=(dt-at)/(.17+.22*hash(s+36));
          if (u<=0 || u>=1) continue;
          const travel=out(at/.17);
          const px=left-len*travel-(8+29*hash(s+19))*size*u;
          const py=z+travel*4-4*u*(1-u)*(3+19*hash(s+22))*size;
          const w=(1-u)*(1+5*hash(s+68));
          row(px,py,w,2,.9*(1-u));
          row(px,py,1,5,1-u*u);
          if (j%3===1) chip(px,py-1,2*size,1-u*u);
        }
      }
    }
    c.fillStyle = previousFill; c.globalAlpha = previousAlpha;
  }
  (typeof window !== 'undefined' ? window : globalThis).WeightFX = {draw};
})();
