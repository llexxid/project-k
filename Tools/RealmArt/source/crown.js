'use strict';
// A chipped tin crown, viewed from slightly below. Strong rim lighting on the left.
// Seat (33, 49). Indices 26–29 are pewter, 12–18 are the live coal in the setting.
const pixel=require('./pixel.cjs');
module.exports=function forgeCrown(){
 const p=pixel(67,53),{outline}=p;
 const shift=(a)=>a.map((v,i)=>i%2?v+10:v);
 const dot=(x,y,c)=>p.dot(x,y+10,c),poly=(c,...a)=>p.poly(c,...shift(a)),line=(c,...a)=>p.line(c,...shift(a));
 const D=1,I=2,B=26,S=27,E=28,H=29;
 // Back plate. A crack interrupts the rim immediately behind the high point.
 poly(I,7,24,18,19,43,18,57,21,58,29,12,34);
 poly(B,12,19,15,12,23,25,35,26,42,18,43,11,47,18,53,21,56,28,21,29);
 poly(S,43,12,43,21,40,24);line(E,42,17,43,12);
 // Right spur has snapped, and one small tin fold curls over the broken edge.
 poly(B,38,30,48,22,52,16,54,12,58,13,60,11,63,11,59,25,55,34,43,35);
 poly(S,51,27,57,14,61,13,57,24,54,29);
 poly(E,50,26,54,14,58,14,55,18);
 line(H,47,23,51,17,54,12,57,13,60,11,63,11);
 line(D,58,13,57,16,59,17,56,21);line(E,61,12,59,20);
 // Bent left blade and low side tooth.
 poly(B,3,8,8,12,15,22,22,26,25,31,11,30,9,26);
 poly(S,3,8,9,14,14,25,11,26);poly(E,3,8,5,10,11,25,9,23);
 line(H,3,8,6,18,10,25);line(D,9,14,14,22,20,25);
 poly(B,17,24,18,16,20,17,25,25);
 poly(E,18,16,20,18,20,24,17,25);
 // Main spear point offset to the wearer's left. A broad bevel stays readable at half-scale.
 poly(D,16,27,23,22,27,15,24,3,26,-8,33,7,34,18,39,22,48,24,39,32,26,36);
 poly(S,18,27,24,22,28,15,25,3,26,-6,32,8,31,25,26,29);
 poly(E,20,26,25,21,28,14,25,3,26,-6,30,6,30,17,27,23);
 poly(H,25,3,26,-7,28,0,29,14);line(H,22,24,26,19,28,13);
 poly(B,28,-1,32,7,33,19,39,23,45,25,34,26,31,24);
 line(E,34,18,37,21,43,24);poly(E,24,3,27,3,29,13,27,15);line(H,26,-7,24,4,27,15);line(S,32,7,30,9,32,11);
 // Crown band wraps around the skull. The face is inked steel between two rolled lips.
 for(let x=9;x<=57;x++){
   const q=Math.round(((x-31)**2)/113), y=27-q;
   const row=[D,E,H,S,B,I,B,B,S,I,E,S,B,D];
   if(x>40){row[1]=S;row[2]=E;row[7]=I;row[10]=S}
   if(x>50||x<13){row[2]=S;row[8]=B;row[10]=B;row[11]=S}
   row.forEach((ink,j)=>dot(x,y+j,ink))
 }
 // Twin angular rivets and a shallow split at the right.
 for(const [x,y] of [[16,31],[44,32],[52,29]]){
  poly(D,x,y-3,x+3,y,x,y+3,x-3,y);
  poly(S,x,y-2,x+1,y,x,y+1,x-1,y);
  line(H,x-1,y,x,y-2)
 }
 line(D,49,25,47,28,49,29,47,33);line(S,50,25,48,28);
 // Black recessed lozenge with a live ember. The bevel frames the glow, not the entire tiara.
 poly(D,30,18,40,30,32,41,21,30);
 poly(E,30,20,38,30,32,39,23,30);
 poly(H,30,20,30,24,25,31,23,30);
 poly(S,30,21,38,30,32,39,31,35);
 poly(I,30,23,36,30,31,36,25,30);
 poly(12,30,24,35,30,31,35,26,30);
 poly(15,30,25,32,30,29,32,27,30);line(17,28,30,30,26);line(19,29,29,30,27);
 outline(1,true);outline(1);
 return p;
};
