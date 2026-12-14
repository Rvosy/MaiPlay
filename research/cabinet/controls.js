import * as T from 'three';
import {RoundedBoxGeometry} from 'three/addons/geometries/RoundedBoxGeometry.js';
import {rad,group,put,box,disc,ring,screw,print,finish,black,rubber,grey,edge,steel,shell} from './shapes.js';
import {glass,band} from './graphics.js';
import idleArt from './idle-2p.png';

const idleMap=await new T.TextureLoader().loadAsync(idleArt);
idleMap.colorSpace=T.SRGBColorSpace;
idleMap.flipY=false;
idleMap.anisotropy=8;
const idleGlass=new T.MeshBasicMaterial({map:idleMap,toneMapped:false});

const cyan=0x1681df, amber=new T.Color(0xffb42e), warm=new T.Color(0xffda79);
const led=finish(0x358aff,.2);
led.emissive.set(0x0c4daa);
const frost=finish(0xc4d1e5,.23);
const socket=finish(0x3b516e);
const radius=316, hinge=274, arm=84;
export const nominalTravel=6;

// 将圆角实体弯成扇形，保留侧壁和背面。Y 沿半径，Z 为面板法线。
function sector(w,h,d,r,crown=0) {
  const g=new RoundedBoxGeometry(w,h,d,4,r);
  const pos=g.attributes.position;
  for(let i=0;i<pos.count;i++) {
    const a=pos.getX(i)/radius, y=pos.getY(i);
    const bulge=crown*(1-(2*y/h)**2);
    pos.setXYZ(i,Math.sin(a)*(radius+y),Math.cos(a)*(radius+y)-radius,pos.getZ(i)+bulge);
  }
  g.computeVertexNormals();
  return g;
}
const cover=sector(Math.PI*radius/4-123,98,13,3);
const seat=sector(122,98,2,0.8);
const cap=sector(112,84,20,6,4);
const inset=sector(104,76,3,1.4,4);
const lens=sector(96,63,2,.85,3);
const line=sector(78,3,1.6,.7);

function button(panel,player,n) {
  const id='P'+player+'_K'+n;
  const mount=group(panel,id+'_Frame');
  mount.rotation.z=-(n-.5)*45*rad;
  put(mount,new T.Mesh(seat,socket),0,radius,1.6);
  const bridge=group(mount,id+'_Cover');
  bridge.rotation.z=22.5*rad;
  put(bridge,new T.Mesh(cover,frost),0,radius,12);
  for(const x of [-49,49]) screw(bridge,x,312,18.5,4.2);
  for(const sign of [-1,1]) {
    const rail=box(mount,edge,sign*60,310,16,6,97,12,2,1);
    rail.rotation.z=-sign*11*rad;
  }
  disc(mount,steel,0,hinge,14,3,96,20).rotation.y=Math.PI/2;
  const pivot=group(mount,id,0,hinge,14);
  const light=finish(0x29a0eb,.19);
  light.emissive.set(cyan);
  put(pivot,new T.Mesh(cap,led),0,radius-hinge,9);
  put(pivot,new T.Mesh(inset,light),0,radius-hinge,18.5);
  put(pivot,new T.Mesh(lens,light),0,radius-hinge,20.5);
  put(pivot,new T.Mesh(line,frost),0,radius-hinge+33,22.5);
  pivot.userData={armMm:arm,travelMm:nominalTravel};
  return {pivot,light,amount:0,velocity:0};
}

// 二阶弹簧的解析解。按住时受下限约束，松手后轻微过冲并回稳。
export function stepKey(key,down,dt,travel) {
  const damping=down?94:51, omega=down?58:46, target=down?1:0;
  const x=key.amount-target, v=key.velocity;
  const decay=Math.exp(-damping*dt), s=Math.sin(omega*dt)/omega, c=Math.cos(omega*dt);
  key.amount=target+decay*(x*c+(v+damping*x)*s);
  key.velocity=decay*(v*c-(damping*v+(omega*omega+damping*damping)*x)*s);
  if((down && key.amount>=1) || (Math.abs(key.amount-target)<.0001 && Math.abs(key.velocity)<.01)) {
    key.amount=target;
    key.velocity=0;
  }
  key.pivot.rotation.x=-Math.asin(travel*key.amount/arm);
  key.light.emissive.set(cyan).lerp(amber,Math.max(0,key.amount));
  key.light.color.set(0x29a0eb).lerp(warm,Math.max(0,key.amount));
}

export function station(panel,player) {
  const x=player===1?-516:516;
  const p=group(panel,'P'+player,x);
  disc(p,grey,0,0,-1,375,3,192);
  ring(p,frost,0,0,5,369,5.5);
  ring(p,shell,0,0,11,370,5);
  ring(p,led,0,0,12,364,2);
  // 右屏白底从斜角看容易透出黑色底板，留出深度间隔。
  disc(p,black,0,0,player===2?5:10,266,10,192);
  ring(p,steel,0,0,13,265,3);
  const face=disc(p,player===2?idleGlass:glass(player),0,0,15,261,1,192);
  if(player===2) {
    // 圆屏共用网格，只给右台单独取景。以原图人物中心为准，保留头脚两端的留白。
    face.geometry=face.geometry.clone();
    const uv=face.geometry.attributes.uv;
    const {width,height}=idleMap.image;
    const centerY=360;
    for(let i=0;i<uv.count;i++) uv.setY(i,(centerY+(.5-uv.getY(i))*width)/height);
  }
  face.rotation.z=Math.PI/2;
  face.name='P'+player+'_Screen';
  const keys=Array.from({length:8},(_,i)=>button(p,player,i+1));
  for(let i=0;i<4;i++) {
    const slot=group(p,'',0,0,0);
    slot.rotation.z=(i+.5)*Math.PI/2;
    box(slot,edge,0,440,1,27,87,5,13,2);
    box(slot,frost,0,440,4,18,76,3,9,1);
  }
  box(p,edge,0,-399,2,74,80,12,30,4);
  box(p,black,0,-396,10,56,61,15,12,4);
  ring(p,steel,0,-406,18,7,2);
  disc(p,rubber,0,-406,18,5,2);

  box(p,edge,0,561,6,811,278,18,21,6);
  print(p,band,0,561,15.5,797,264);
  box(p,black,0,560,20,636,249,14,23,5);
  box(p,socket,0,560,27,571,203,4,12,1);
  print(p,glass(player,true),0,560,29.5,548,192).name='P'+player+'_SubScreen';
  for(const dx of [-385,385]) {
    for(const dy of [-108,108]) screw(p,dx,561+dy,16);
  }
  return keys;
}
