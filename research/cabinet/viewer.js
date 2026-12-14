import * as T from 'three';
import {RoomEnvironment} from 'three/addons/environments/RoomEnvironment.js';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
import {GLTFExporter} from 'three/addons/exporters/GLTFExporter.js';
import {cabinet} from './cabinet.js';
import {nominalTravel,stepKey} from './controls.js';
import {artwork} from './shapes.js';

const canvas=document.querySelector('canvas');
const renderer=new T.WebGLRenderer({canvas,antialias:true,alpha:true});
renderer.setPixelRatio(Math.min(2,devicePixelRatio));
renderer.toneMapping=T.NeutralToneMapping;
renderer.toneMappingExposure=.87;
renderer.shadowMap.enabled=true;
renderer.shadowMap.type=T.PCFSoftShadowMap;
const scene=new T.Scene(), camera=new T.PerspectiveCamera(31,1,.025,30);
const controls=new OrbitControls(camera,canvas);
controls.minDistance=.11; controls.maxDistance=14;
controls.maxPolarAngle=Math.PI*.54;
const studio=new RoomEnvironment();
const pmrem=new T.PMREMGenerator(renderer);
scene.environment=pmrem.fromScene(studio,.04).texture;
scene.environmentIntensity=.43;
studio.dispose(); pmrem.dispose();

const {model,keys}=cabinet();
scene.add(model);
model.traverse(o=>{if(o.isMesh) o.receiveShadow=o.castShadow=true});
function lamp(x,y,z,color,intensity) {
  const l=new T.DirectionalLight(color,intensity);
  l.position.set(x,y,z);
  l.target.position.set(0,1,.38);
  scene.add(l,l.target);
  return l;
}
const sun=lamp(-3,6,4,0xfff8f0,1.31);
sun.castShadow=true;
sun.shadow.mapSize.set(2048,2048);
Object.assign(sun.shadow.camera,{left:-1.8,right:1.8,top:1.8,bottom:-1.8,near:1,far:12});
sun.shadow.normalBias=.0016;
sun.shadow.bias=-.00015;
lamp(3,3,-2,0xc3dfff,1.63);
lamp(4,2,2,0xd2eaff,.31);
lamp(-2,2,-3,0xfff5eb,1.05);
const ground=new T.Mesh(new T.PlaneGeometry(20,20),new T.ShadowMaterial({opacity:.11}));
ground.rotation.x=-Math.PI/2;
scene.add(ground); ground.receiveShadow=true;
const contact=artwork(512,256,c=>{
  c.filter='blur(18px)'; c.fillStyle='#030918'; c.fillRect(64,66,384,124);
},true);
contact.transparent=true;
const shadow=new T.Mesh(new T.PlaneGeometry(2.76,1.54),contact);
shadow.rotation.x=-Math.PI/2; shadow.position.set(0,.0001,.363); scene.add(shadow);

const angleButtons=[...document.querySelectorAll('nav button')];
const views=[
  [[0,.984,.49],[.57,.175,1],5.97],
  [[0,.977,.39],[0,.065,1],5.6],
  [[0,1.08,.63],[1,.022,.014],5.84],
  [[0,1.02,.36],[-.44,.2,-1],5.93],
  [[.516,1.274,.57],[.17,.39,1],1.82],
  [[.637,1.555,.47],[.88,-.065,.51],.54]
];
let view=0, dirty=true;
function setView(index) {
  view=index;
  demo.textContent=index===5 ? "慢动作试按" : "轮流试按";
  angleButtons.forEach((b,i)=>b.setAttribute('aria-pressed',i===index));
  const [focus,dir,distance]=views[index];
  const wide=index<4 ? .98 : index===4 ? .97 : 1.08;
  controls.target.set(...focus);
  camera.position.set(...dir).normalize().multiplyScalar(distance*Math.max(1,wide/camera.aspect)).add(controls.target);
  controls.update(); dirty=true;
}
function resize(){
  renderer.setSize(innerWidth,innerHeight,false);
  camera.aspect=innerWidth/innerHeight;
  camera.updateProjectionMatrix();
  setView(view);
}
addEventListener('resize',resize);
angleButtons.forEach((b,i)=>b.onclick=()=>setView(i));
controls.addEventListener('start',()=>angleButtons.forEach(b=>b.setAttribute('aria-pressed',false)));
controls.addEventListener('change',()=>dirty=true);

const held=new Map(), pending=new Set(), ray=new T.Raycaster();
const demo=document.querySelector('#demo'), hold=document.querySelector('#hold');
const slider=document.querySelector('input');
let start=null, travel=nominalTravel;
resize();
slider.value=travel;
slider.oninput=()=>{
  travel=+slider.value;
  document.querySelector('output').textContent=travel+' mm';
  dirty=true;
};
function stop(){
  held.clear(); pending.clear(); start=null;
  demo.setAttribute('aria-pressed',false);
}
demo.onclick=()=>{
  if(start!==null) stop();
  else {start=performance.now(); demo.setAttribute('aria-pressed',true)}
};
// 快点的按下和抬起可能落在同一帧内，保留一次触发。
function hit(source,index){
  held.set(source,index);
  pending.add(index);
}
function press(e,i){
  e.stopImmediatePropagation();
  e.currentTarget.setPointerCapture(e.pointerId);
  hit(e.pointerId,i);
}
canvas.addEventListener('pointerdown',e=>{
  if(e.button!==0) return;
  ray.setFromCamera(new T.Vector2(2*e.clientX/innerWidth-1,1-2*e.clientY/innerHeight),camera);
  const first=ray.intersectObject(model)[0];
  if(!first) return;
  const index=keys.findIndex(k=>first.object.parent===k.pivot);
  if(index>=0) press(e,index);
},true);
hold.onpointerdown=e=>press(e,8);
for(const el of [hold,canvas]) el.addEventListener('lostpointercapture',e=>held.delete(e.pointerId));
addEventListener('keydown',e=>{
  if(/^[1-8]$/.test(e.key)) hit(e.code,7+Number(e.key));
  if(e.target===hold && ['Space','Enter'].includes(e.code)) hit(e.code,8);
});
addEventListener('keyup',e=>held.delete(e.code));
addEventListener('blur',stop);
let last=performance.now();
function frame(now) {
  const dt=Math.max(0,(now-last)/1000); last=now;
  const pressed=new Set([...held.values(),...pending]);
  pending.clear();
  if(start!==null) {
    const t=(now-start)/(view===5?1000:290);
    if(t%1<.55) {
      const n=view===5?0:Math.floor(t)%8;
      pressed.add(8+n); if(view<4) pressed.add(7-n);
    }
  }
  if(hold.ariaPressed!==String(pressed.has(8))) hold.ariaPressed=String(pressed.has(8));
  keys.forEach((key,i)=>{
    const down=pressed.has(i);
    if(key.amount===Number(down) && !key.velocity && !dirty) return;
    stepKey(key,down,start!==null && view===5 ? dt/5 : dt,travel);
    dirty=true;
  });
  if(dirty) { renderer.render(scene,camera); dirty=false }
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);

document.querySelector('#save').onclick=async()=>{
  stop();
  for(const key of keys) stepKey(key,false,1,travel);
  dirty=true;
  const rest=model.clone();
  const clips=keys.map(key=>{
    const pivot=rest.getObjectByName(key.pivot.name);
    pivot.rotation.x=0;
    pivot.userData={...pivot.userData,travelMm:travel};
    const times=[],values=[];
    const sample={...key,pivot:new T.Group(),light:key.light.clone(),amount:0,velocity:0};
    for(let i=0;i<=48;i++){
      stepKey(sample,i>0 && i<21,1/120,travel);
      times.push(i/120); values.push(...sample.pivot.quaternion.toArray());
    }
    const track=new T.QuaternionKeyframeTrack(pivot.name+'.quaternion',times,values);
    return new T.AnimationClip(pivot.name,.4,[track]);
  });
  const result=await new GLTFExporter().parseAsync(rest,{binary:true,animations:clips});
  const a=document.createElement('a');
  a.href=URL.createObjectURL(new Blob([result],{type:'model/gltf-binary'}));
  a.download='MaiPlay.glb'; a.click();
  setTimeout(()=>URL.revokeObjectURL(a.href),1000);
};
