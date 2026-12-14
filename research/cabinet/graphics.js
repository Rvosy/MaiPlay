import {artwork} from './shapes.js';

const spectrum=['#ff3044','#ff8b19','#ffcf14','#83d53a','#0acfd4','#2484fa'];
const tau=2*Math.PI;
function arc(c,x,y,r,color,line,start=0,end=tau) {
  c.beginPath(); c.arc(x,y,r,start,end);
  c.strokeStyle=color; c.lineWidth=line; c.stroke();
}
function text(c,label,x,y,size,color,border=0) {
  c.font='900 '+size+'px "Arial Black", sans-serif';
  c.textAlign='center'; c.textBaseline='middle';
  c.lineJoin='round';
  if(border) {
    c.strokeStyle='#fff'; c.lineWidth=border*1.6; c.strokeText(label,x,y);
    c.strokeStyle='#111636'; c.lineWidth=border; c.strokeText(label,x,y);
  }
  c.fillStyle=color; c.fillText(label,x,y);
}
function wordmark(c,x,y,size) {
  c.save(); c.translate(x,y); c.transform(1,0,-.19,1,0,0);
  const grad=c.createLinearGradient(0,-size*.4,0,size*.38);
  for(const [v,col] of [[0,'#fff'],[.5,'#fff'],[.51,'#a7fcff'],[1,'#28ccff']]) grad.addColorStop(v,col);
  text(c,'MaiPlay',0,0,size,grad,size*.115);
  c.restore();
}
export const logo=artwork(1024,280,c=>wordmark(c,512,137,206),false,true);
export const badge=artwork(640,310,c=>text(c,'奶娃',320,151,272,'#d7dae1'),false,true);
export const band=artwork(1536,512,(c,w,h)=>{
  c.fillStyle='#ff3641'; c.fillRect(0,0,w,h);
  spectrum.forEach((col,i)=>arc(c,w/2,1840,1880-63*i,col,66));
});
export const matArt=artwork(2048,768,(c,w,h)=>{
  c.fillStyle='#ef2432'; c.fillRect(0,0,w,h);
  c.save(); c.scale(1,.71);
  [...spectrum,'#fff'].forEach((col,i)=>arc(c,w/2,-320,1110-102*i,col,112));
  c.restore();
  wordmark(c,w/2,h*.60,217);
  text(c,'1P',165,628,66,'white'); text(c,'2P',w-165,628,66,'white');
  for(const x of [165,w-165]) arc(c,x,625,84,'white',7);
});
export const grille=artwork(512,512,(c,w,h)=>{
  c.fillStyle='#1e202a'; c.fillRect(0,0,w,h);
  c.globalCompositeOperation='destination-out';
  for(let j=0;j<45;j++) for(let i=0;i<40;i++){
    c.beginPath(); c.arc(i*14+(j%2)*7,j*12,5,0,tau); c.fill();
  }
},false,true);

export function glass(player,sub=false) {
  if(player===2 && sub) return artwork(1,1,c=>{
    c.fillStyle='#fdffff'; c.fillRect(0,0,1,1);
  },true);
  return artwork(1024,sub?360:1024,(c,w,h)=>{
    const accent=player===1?'#29f6ff':'#ff62b6';
    const grad=c.createLinearGradient(0,0,w,h);
    grad.addColorStop(0,player===1?'#0272a6':'#752685');
    grad.addColorStop(.52,'#131943'); grad.addColorStop(1,'#393ca8');
    c.fillStyle=grad; c.fillRect(0,0,w,h);
    c.translate(w/2,h/2);
    for(let i=-24;i<=24;i++){
      c.fillStyle='#ffffff0b'; c.fillRect(i*52,-520,2,1040); c.fillRect(-520,i*52,1040,2);
    }
    if(sub) {
      for(let i=-24;i<=24;i++){
        const a=14+Math.pow(Math.sin(i*.74),2)*87;
        c.fillStyle=accent; c.fillRect(i*23,-a,10,a*2);
      }
      c.fillStyle='#101830'; c.fillRect(-275,-90,550,180);
      text(c,player+'P     READY',0,8,77,'#fff');
      return;
    }
    c.lineCap='round';
    arc(c,0,0,500,accent,19); arc(c,0,0,370,'#b2e4ff66',3);
    for(let i=0;i<96;i++) {
      const a=i*tau/96;
      arc(c,0,0,458,i%12===0?'#ffffff':accent,i%12===0?28:6,a,a+.019);
      if(i%12===0) {
        arc(c,0,0,409,'#fff',8,a+.08,a+.7);
        arc(c,0,0,322,spectrum[i/12%6],11,a+.2,a+.6);
      }
    }
    for(let i=0;i<22;i++){
      c.save(); c.rotate(i*2.4); c.translate(250+(i*47)%140,0);
      const r=i%3===1?14:6;
      c.fillStyle='#fff'; c.fillRect(-r,-r,r*2,r*2); c.restore();
    }
    text(c,player+'P',0,-171,68,accent);
    wordmark(c,0,0,165);
    text(c,'T O U C H    T O    S T A R T',0,158,26,'#ffffff');
  },true);
}
