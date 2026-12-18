// Rigid joint chains in a side-view orthographic camera. The spar, elbow,
// wrist and membrane rays have independent elevation and depth rotations.
// Bind-pose UVs are fixed. Render triangles directly into the indexed cell.
function makeKinetics(parts,W,H,O) {
 const {sin,cos,atan2,hypot,round,floor,ceil,min,max,PI,abs,acos}=Math,D=PI/180;
 const sat=t=>max(0,min(1,t)),ease=t=>(t=sat(t),t*t*(3-2*t)),mix=(a,b,t)=>a+(b-a)*t;
 function mesh(part,s) {
   const {w,h}=part,L=ceil(w/s),R=ceil(h/s),verts=[],faces=[];
   for(let j=0;j<=R;j++)for(let i=0;i<=L;i++){
     const n=verts.length;
     verts.push({u:min(i*s,w)-.5,v:min(j*s,h)-.5,x:0,y:0,z:0});
     if(i&&j){let k=n-L-2;faces.push(k,k+1,n,k,n,n-1)}
   }
   return {part,verts,faces};
 }
 const fan=mesh(parts.wing,7),rudder=mesh(parts.tail,5),leg=mesh(parts.haunch,5);
 function raster(mesh,out,ink){
   const {verts,faces,part}=mesh,{w,h,b}=part;
   for(let i=0;i<faces.length;i+=3){
    const a=verts[faces[i]],e=verts[faces[i+1]],f=verts[faces[i+2]];
    const bx=e.x-a.x,by=e.y-a.y,cx=f.x-a.x,cy=f.y-a.y,det=bx*cy-cx*by;
    if(abs(det)<.0001)continue;
    const x0=max(0,ceil(min(a.x,e.x,f.x))),x1=min(W-1,floor(max(a.x,e.x,f.x)));
    const y0=max(-O,ceil(min(a.y,e.y,f.y))),y1=min(H-O-1,floor(max(a.y,e.y,f.y)));
    const ub=e.u-a.u,vb=e.v-a.v,uc=f.u-a.u,vc=f.v-a.v;
    for(let y=y0;y<=y1;y++){
     let t=((x0-a.x)*cy-(y-a.y)*cx)/det,q=((y-a.y)*bx-(x0-a.x)*by)/det;
     for(let x=x0;x<=x1;x++,t+=cy/det,q-=by/det){
      if(t<-.000001||q<-.000001||t+q>1.000001)continue;
      const u=round(a.u+ub*t+uc*q),v=round(a.v+vb*t+vc*q);
      if(u>=0&&v>=0&&u<w&&v<h){
        const color=b[v*w+u];if(color)out[(y+O)*W+x]=ink[color];
      }
     }
    }
   }
 }
 function bone(from,dx,dy,theta,depth){
   const a=theta*D,p=depth*D,c=cos(a)*cos(p),s=sin(a)*cos(p);
   return [from[0]+c*dx-s*dy,from[1]+s*dx+c*dy,from[2]+hypot(dx,dy)*sin(p)];
 }
 // A membrane ray is a two-segment finger, not a rotation of the whole wing.
 function wing(out,ink,x,y,far,s){
   const {drive,elbow,wrist,tip,open}=s,side=far?-1:1;
   const z=far?1.04:1,shoulder=[0,0,0];
   const alpha=3+drive*21-2*open,beta=(far?4:6)+elbow*(far?12:16)-2*open;
   const e=bone(shoulder,42,-59,alpha,(17+25*drive-9*open)*z);
   const k=bone(e,6,-87,beta,(15+31*elbow-10*open)*z);
   const cw=cos(beta*D),sw=sin(beta*D),ca=cos(alpha*D),sa=sin(alpha*D);
   // Web supported by four independently jointed digits; the outside finger
   // leads, the longer trailing edge changes direction a few ticks later.
   const fingers=[[43,106,18],[75,139,13],[162,172,4],[162,88,0]].map(([dx,dy,fold],i)=>{
    const r=hypot(dx,dy),b=atan2(dy,dx);
    const distal=mix(tip,wrist,[.14,.03,.19,.52][i]);
    const mid=bone(k,dx*.5,dy*.5,4+wrist*22-open*5+(i-2)*drive*1.2,13+drive*16+wrist*7+fold*.2-open*7);
    const end=bone(mid,dx*.5,dy*.5,4+distal*23-open*7+(i-2)*drive*1.8,12+fold*.33+distal*19+drive*12-open*7);
    return {k,mid,end,r,b};
   });
   function sampleRay(ray,f,d){
     const p=ray.mid[d],s=ray.k[d],u=ray.end[d];
     return f<.5?mix(s,p,f*2):mix(p,u,f*2-1);
   }
   const sx=far?-.722:.946,sy=far?.847:1;
   for(let v of fan.verts){
     const u=v.u,j=v.v;
     // The upper arm and wrist meet at an unbroken elbow shell.
     let low=ease((j-95)/20),h=1-low;
     const t=sat((164-j)/59),q=sat((105-j)/87);
     const dx=u-18-42*t,dy=j-164+59*t;
     const ux=u-60-6*q,uy=j-105+87*q;
     const armX=low*(e[0]*t+ca*dx-sa*dy)+h*(mix(e[0],k[0],q)+cw*ux-sw*uy);
     const armY=low*(e[1]*t+sa*dx+ca*dy)+h*(mix(e[1],k[1],q)+sw*ux+cw*uy);
     const U=u-66,V=j-18,r=hypot(U,V),b=atan2(V,U);
     // Pick the two adjacent finger chains. Interpolate their displacements,
     // keeping the large bones rigid and the web taut between them.
     let l=0;while(l<2&&b<fingers[l+1].b)l++;
     const a=fingers[l],c=fingers[l+1];
     const g=sat((a.b-b)/(a.b-c.b)),d1=r/a.r,d2=r/c.r;
     const u1=cos(a.b)*r,v1=sin(a.b)*r,u2=cos(c.b)*r,v2=sin(c.b)*r;
     const xx=mix(sampleRay(a,d1,0)-u1,sampleRay(c,d2,0)-u2,g)+U;
     const yy=mix(sampleRay(a,d1,1)-v1,sampleRay(c,d2,1)-v2,g)+V;
     const membrane=ease((U-1)/32)*ease((r-8)/22);
     const flex=Math.sin(g*PI)*Math.sin(min(1,mix(d1,d2,g))*PI)*4*(wrist-tip);
     v.x=x+sx*mix(armX,xx,membrane);
     v.y=y+sy*mix(armY,yy+flex,membrane);
   }
   raster(fan,out,ink);
   return {wrist:[x+k[0]*sx,y+k[1]*sy],elbow:[x+e[0]*sx,y+e[1]*sy],tip:[x+sx*fingers[2].end[0],y+sy*fingers[2].end[1]]};
 }
 // Ten short links carry a delayed pulse from the pelvis toward the barb.
 function tail(out,ink,x,y,angles){
   const points=[[x,y,0]];
   for(let i=0;i<10;i++){
     const p=points[i],q=bone(p,16,1,angles[i],16);
     q[1]=min(399,q[1]);points.push(q);
   }
   for(let v of rudder.verts){
     const t=(v.u-14)/16,i=max(0,min(9,floor(t))),a=angles[i]*D;
     const dy=v.v-(26+t),p=points[i],q=points[i+1];
     v.x=mix(p[0],q[0],t-i)-sin(a)*dy;
     v.y=mix(p[1],q[1],t-i)+cos(a)*dy;
   }
   raster(rudder,out,ink);
 }
 // Hock and toe pads: keep the contact patch fixed as the pelvis compresses.
 function thigh(out,ink,hipX,hipY,footX,footY,scale,air){
   const foot=[footX,footY,0],toeAngle=-air*22;
   const hock=bone(foot,39*scale,-43*scale,toeAngle*.55,0);
   const dx=hock[0]-hipX,dy=hock[1]-hipY,dist=hypot(dx,dy);
   const l0=44*scale,l1=40*scale,d=max(5,min(l0+l1-.1,dist));
   const dir=atan2(dy,dx)+acos(max(-1,min(1,(l0*l0+d*d-l1*l1)/(2*l0*d))));
   const knee=bone([hipX,hipY,0],l0,0,dir/D,0);
   const upper=dir-atan2(33,-29),lower=atan2(hock[1]-knee[1],hock[0]-knee[0])-atan2(26,30);
   const c=cos(upper),s=sin(upper),p=cos(lower),q=sin(lower),a=cos(toeAngle*.55*D),b=sin(toeAngle*.55*D);
   for(let v of leg.verts){
     const u=v.u,j=v.v,r=ease((j-40)/24),z=ease((j-69)/19);
     const xx=(u-37)*scale,yy=(j-52)*scale;
     const x=hipX+c*(u-66)*scale-s*(j-19)*scale,y=hipY+s*(u-66)*scale+c*(j-19)*scale;
     const sx=knee[0]+p*xx-q*yy,sy=knee[1]+q*xx+p*yy;
     const bx=footX+scale*(a*(u-28)-b*(j-121)),by=footY+scale*(b*(u-28)+a*(j-121));
     v.x=mix(mix(x,sx,r),bx,z);v.y=mix(mix(y,sy,r),by,z);
   }
   raster(leg,out,ink);
 }
 return {wing,tail,thigh};
}
if(typeof module!=='undefined')module.exports=makeKinetics;
