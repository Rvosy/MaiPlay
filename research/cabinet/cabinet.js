import * as T from 'three';
import {rad,group,box,disc,ring,screw,print,profile,black,rubber,steel,red,gold,shell,edge,grey,blue,finish} from './shapes.js';
import {matArt,grille,logo,badge} from './graphics.js';
import {station} from './controls.js';

const graphite=finish(0x363a43,.46), trim=finish(0x78818d,.34,.6);
const visorRed=red.clone();
visorRed.emissive.set(0x9a0c0a);
const electric=finish(0x44ddff);
electric.emissive.set(0x00ccee);
const tilt=19*rad, height=1273, depth=545;
function slope(y) { return depth-12/Math.cos(tilt)-(y-height)*Math.tan(tilt); }

// 将侧视图的曲面截面沿横轴展开。前壳下缘为连续收腰曲线。
function body(root) {
  const belly=[[slope(1940),1940],[slope(872),872]];
  for(let i=1;i<=28;i++){
    const a=i/28, b=1-a;
    belly.push([b*b*slope(872)+2*b*a*748+a*a*620,872*b*b+2*b*a*673+537*a*a]);
  }
  for(const sign of [-1,1]) {
    const side=group(root,sign<0?'Left':'Right');
    const x=sign*477;
    profile(side,graphite,x,951,[[32,348],[32,1820],[59,1906],[141,1930],[296,1930],[462,348]],4);
    profile(side,shell,sign*516,827,[...belly,[476,364],[460,364],[172,1815],[177,1940]],12);
    // 下壳标识贴合曲面，侧视时边缘不悬空。
    const decal=new T.PlaneGeometry(358,150,20,32);
    decal.rotateZ(.22);
    const pos=decal.attributes.position;
    for(let i=0;i<pos.count;i++) {
      const y=730+pos.getY(i);
      const n=belly.findIndex(point=>point[1]<y);
      const [z0,y0]=belly[n-1], [z1,y1]=belly[n];
      const slope=(z1-z0)/(y1-y0);
      pos.setXYZ(i,pos.getX(i)+sign*516+119,y,z0+slope*(y-y0)+12*Math.hypot(1,slope)+1.2);
    }
    decal.computeVertexNormals();
    side.add(new T.Mesh(decal,badge));
    const cheek=group(side,'SidePanel',sign*953,0,0);
    cheek.rotation.y=sign*Math.PI/2;
    box(cheek,black,-sign*235,598,1,116,61,6,9,2);
    box(cheek,grey,-sign*235,599,5,99,41,4,5,1);
    box(cheek,rubber,-sign*235,595,9,92,23,6,3,1);
    box(cheek,steel,-sign*235,614,10,85,9,7,4,2);
    for(const y of [407,891,1370,1680]) screw(cheek,-sign*58,y,1);
    const rear=group(side,'Back',x,0,28);
    rear.rotation.y=Math.PI;
    for(const y of [615,1360]) {
      box(rear,black,0,y,0,795,596,12,6,2);
      box(rear,graphite,0,y,5,788,590,9,5,2);
      box(rear,black,0,y+258,10,49,59,7,4,2);
      disc(rear,steel,0,y+258,16,10,8);
      for(const dx of [-375,375]) for(const dy of [-274,274]) screw(rear,dx,y+dy,10);
    }
    for(const y of [205,1750]){
      box(rear,black,sign*156,y,0,255,119,14,4,1);
      for(let j=-9;j<=9;j++) box(rear,trim,sign*156+j*13,y,9,4,112,5);
    }
    box(rear,rubber,-sign*186,197,1,189,99,15,5,1);
    box(rear,black,-sign*186,197,10,95,56,8);
    box(rear,red,-sign*168,197,18,15,24,4);
    box(rear,steel,-sign*156,1750,14,83,34,28,3,1);
  }
  profile(root,graphite,0,202,[[28,344],[28,1928],[280,1928],[620,864],[620,530],[450,344]],2);
  profile(root,edge,0,174,[[436,354],[436,877],[631,873],[631,527],[470,354]],5);
  box(root,trim,0,719,632,132,277,6,3,1);
  box(root,edge,0,719,636,126,270,5,3,1);
  disc(root,steel,0,823,643,13,11);
  box(root,black,0,706,643,65,151,14,4,1);
  box(root,trim,0,750,652,7,41,4);
  box(root,rubber,0,671,653,42,41,9,4,1);
  box(root,steel,0,682,657,38,5,4);
}

function tower(panel) {
  const c=group(panel,'Reader',0,0,-10);
  box(c,edge,0,134,0,178,1119,16,8,3);
  for(const [y,h] of [[407,376],[67,293],[-222,266]]) {
    box(c,shell,0,y,10,161,h,8,4,1);
    for(const x of [-63,63]) for(const sign of [-1,1]) screw(c,x,y+sign*(h/2-18),14,5);
  }
  box(c,steel,0,608,25,144,93,59,18,7);
  box(c,black,0,608,54,119,72,12,22,5);
  ring(c,trim,0,608,60,25,4);
  disc(c,black,0,608,61,21,5);
  disc(c,blue,-8,619,64,5,2);
  disc(c,electric,44,608,61,3,3);
  for(const sign of [-1,1]) {
    disc(c,black,sign*38,161,17,24,7,3).rotation.z=-sign*Math.PI/2;
    disc(c,sign<0?blue:red,sign*38,161,22,20,6,3).rotation.z=-sign*Math.PI/2;
    box(c,rubber,sign*37,-295,24,65,9,21,3,1);
  }
  box(c,black,0,57,18,82,143,11,5,2);
  box(c,electric,0,104,24,58,19,3);
  box(c,shell,0,37,25,61,82,5,6,2);
  ring(c,red,0,37,28,19,1);
  box(c,gold,0,-47,16,36,31,4);
  box(c,rubber,0,303,17,116,71,5);
  box(c,gold,0,332,20,116,11,2);
  for(let i=0;i<5;i++) box(c,edge,0,318-9*i,20,94-i%2*19,3,2);
  box(c,steel,0,-355,31,162,24,74,6,2);
}

function speaker(p,x,y,r) {
  disc(p,black,x,y,0,r,10);
  ring(p,rubber,x,y,5,r*.87,r*.09);
  disc(p,graphite,x,y,6,r*.78,5);
  disc(p,black,x,y,9,r*.31,4);
  ring(p,black,x,y,8,r*.98,3);
  disc(p,grille,x,y,14,r*.97,1);
}

function plinth(root) {
  profile(root,rubber,0,1900,[[36,70],[36,342],[599,342],[676,102],[641,70]],5);
  for(const sign of [-1,1]) {
    const p=group(root,'Bass',sign*477,204,649);
    p.rotation.x=-12*rad;
    box(p,graphite,0,0,0,951,264,38,9,4);
    speaker(group(p,'Woofer',0,0,22),sign*39,0,96);
    for(const x of [-454,454]) for(const y of [-110,110]) screw(p,x,y,19,3);
    box(root,edge,sign*515,351,481,623,14,44,6,2);
    for(const x of [sign*49,sign*908]) for(const z of [80,558]) {
      disc(root,steel,x,34,z,10,65).rotation.x=Math.PI/2;
      disc(root,rubber,x,4,z,29,8).rotation.x=Math.PI/2;
      disc(root,steel,x,10,z,24,6).rotation.x=Math.PI/2;
      disc(root,steel,x,48,z,17,13,6).rotation.x=Math.PI/2;
    }
    for(const z of [124,481]) for(const dx of [-321,321])
      disc(root,black,sign*477+dx,43,z,37,39).rotation.y=Math.PI/2;
  }
  const door=group(root,'CashBox',-59,204,670);
  door.rotation.x=-12*rad;
  box(door,black,0,0,0,231,235,13,4,1);
  box(door,graphite,0,0,7,218,221,6,4,1);
  disc(door,steel,-79,0,14,11,12);
  box(door,black,-79,0,20,3,12,1);

  const floor=group(root,'Mat',0,4,974);
  floor.rotation.x=-Math.PI/2;
  box(floor,black,0,0,0,1890,736,8,22,2);
  print(floor,matArt,0,0,4.5,1868,716);
}

function canopy(root) {
  profile(root,graphite,0,1850,[[28,1821],[28,2106],[159,2153],[315,2069],[361,2051],[299,1931],[188,1821]],7);
  const visor=group(root,'Visor',0,2068.4,398);
  visor.rotation.x=41*rad;
  box(visor,visorRed,0,0,0,1850,316,51,77,13);
  box(visor,visorRed,0,95,25,1850,118,27,55,8);
  box(visor,black,0,-68,27,1682,130,14,45,5);
  for(const x of [-695,-345,345,695]) {
    const cluster=group(visor,'Speaker',x,-68,36);
    box(cluster,rubber,0,0,0,180,107,8,50,3);
    speaker(cluster,Math.sign(x)*26,0,49);
    speaker(cluster,-Math.sign(x)*49,0,23);
  }
  box(root,black,0,1934,359,277,78,46,30,7);
  print(root,logo,0,1936,383,266,72);
  for(const sign of [-1,1]){
    const ear=group(root,'SideCap',sign*927.5,1795,186);
    ear.rotation.y=sign*Math.PI/2;
    box(ear,graphite,sign*52,188,24,108,402,67,42,9).rotation.z=-sign*19*rad;
    disc(ear,rubber,0,0,19,159,47);
    disc(ear,red,0,0,48,152,31);
    disc(ear,gold,0,0,65,130,12);
    disc(ear,blue,0,0,72,113,7);
    disc(ear,shell,0,0,77,101,7);
    ring(ear,steel,0,0,80,89,3);
    for(let i=0;i<3;i++) screw(ear,82*Math.cos(i*2.094),82*Math.sin(i*2.094),80,5);
    print(ear,logo,0,0,81,159,44);
  }
}

export function cabinet() {
  const model=new T.Group();
  model.name='MaiPlay';
  model.scale.setScalar(.001); // 尺寸按毫米建模，导出采用 glTF 的米制。
  body(model);
  plinth(model);
  canopy(model);
  const panel=group(model,'Panel',0,height,depth);
  panel.rotation.x=-tilt;
  tower(panel);
  const keys=[...station(panel,1),...station(panel,2)];
  return {model,keys};
}
