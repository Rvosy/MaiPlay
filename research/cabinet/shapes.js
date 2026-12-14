import * as T from 'three';

export const rad = Math.PI / 180;
export const finish = (color, roughness=.4, metalness=0) =>
  new T.MeshStandardMaterial({ color, roughness, metalness });
export const shell = finish(0xeeeef0,.27), edge = finish(0xd7dce3,.3), grey = finish(0x939eac),
  black = finish(0x1d1e28,.34), rubber = finish(0x35373d,.68), steel = finish(0xb1bdca,.24,.78),
  red = finish(0xf52c38,.26), blue = finish(0x028dde), gold = finish(0xffbc26);

export function put(parent, obj, x, y, z) {
  obj.position.set(x,y,z);
  parent.add(obj);
  return obj;
}
export function group(parent,name,x=0,y=0,z=0) {
  const g = put(parent,new T.Group(),x,y,z);
  g.name = name;
  return g;
}

const cache = new Map();
function part(parent,mat,x,y,z,key,build) {
  if (!cache.has(key)) cache.set(key,build());
  return put(parent,new T.Mesh(cache.get(key),mat),x,y,z);
}

function extrude(shape,depth,r) {
  return new T.ExtrudeGeometry(shape,{
    depth:depth-2*r, bevelEnabled:r>0, bevelThickness:r, bevelSize:r, bevelSegments:4,curveSegments:10
  }).translate(0,0,r-depth/2);
}

export function box(p,m,x,y,z,w,h,d,corner=0,bevel=0) {
  return part(p,m,x,y,z,'b'+[w,h,d,corner,bevel],()=>{
    if (!corner) return new T.BoxGeometry(w,h,d);
    const b = Math.min(bevel,d*.49,corner-.01);
    const a=w/2-b, c=h/2-b, r=Math.min(corner-b,a,c);
    const s=new T.Shape();
    s.moveTo(-a+r,-c);
    s.lineTo(a-r,-c); s.absarc(a-r,-c+r,r,-Math.PI/2,0);
    s.lineTo(a,c-r); s.absarc(a-r,c-r,r,0,Math.PI/2);
    s.lineTo(-a+r,c); s.absarc(-a+r,c-r,r,Math.PI/2,Math.PI);
    s.lineTo(-a,-c+r); s.absarc(-a+r,-c+r,r,Math.PI,1.5*Math.PI);
    return extrude(s,d,b);
  });
}

// 截面顶点使用 (向前深度, 离地高度)，拉伸方向为机柜横轴。
export function profile(p,m,x,w,points,b=0) {
  const shape = new T.Shape(points.map(([z,y])=>new T.Vector2(-z,y)));
  const obj=part(p,m,x,0,0,'p'+[w,b,...points],()=>extrude(shape,w,b));
  obj.rotation.y=Math.PI/2;
  return obj;
}

export function disc(p,m,x,y,z,r,d,steps=64) {
  return part(p,m,x,y,z,'d'+[r,d,steps],()=>
    new T.CylinderGeometry(r,r,d,steps).rotateX(Math.PI/2));
}

export function ring(p,m,x,y,z,r,tube) {
  return part(p,m,x,y,z,'r'+[r,tube],()=>new T.TorusGeometry(r,tube,12,r>200?192:64));
}

export function screw(p,x,y,z,r=4) {
  disc(p,grey,x,y,z,r+1,1,16);
  disc(p,steel,x,y,z+.8,r,1.6,16);
  for (const angle of [.32,1.89]) box(p,rubber,x,y,z+1.7,r*1.35,r*.28,.3).rotation.z=angle;
}

export function print(p,mat,x,y,z,w,h) {
  return part(p,mat,x,y,z,'t'+[w,h],()=>new T.PlaneGeometry(w,h));
}

export function artwork(w,h,paint,lit=false,cutout=false) {
  const canvas=document.createElement('canvas');
  canvas.width=w; canvas.height=h;
  paint(canvas.getContext('2d'),w,h);
  const map=new T.CanvasTexture(canvas);
  map.colorSpace=T.SRGBColorSpace;
  map.anisotropy=8;
  const options={map,alphaTest:cutout ? .4 : 0};
  return lit ? new T.MeshBasicMaterial({...options,toneMapped:false}) : new T.MeshStandardMaterial(options);
}
