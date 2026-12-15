'use strict';

// Immediate-mode recorder for the village's animated layers. Each instance is
// eight float4s. Geometry and gradient coordinates stay in local units, with
// an inverse affine map for the pixel shader. No frames or poses are replayed.
const SIZE=480, MAX_SHAPES=8192, MAX_POINTS=65536, MAX_PATH=128;
const TAU=Math.PI*2, ERROR=0.13, BYTE=1/255;
const {abs,min,max,sqrt,ceil,cos,sin}=Math;
const palette=new Map([['white',0xffffffff]]);

function fixedColor(css){
  let color=palette.get(css);
  if(color!==undefined)return color;
  if(css[0]!=='#'||!/^#(?:[\da-f]{3,4}|[\da-f]{6}|[\da-f]{8})$/i.test(css))
    throw new TypeError('Unsupported paint '+css);
  const hex=Number.parseInt(css.slice(1),16);
  if(css.length<=5){
    const n=css.length===4?(hex<<4)|15:hex;
    color=((n>>12)*17<<24)|((n>>8&15)*17<<16)|((n>>4&15)*17<<8)|(n&15)*17;
  }else color=css.length===7?(hex<<8)|255:hex;
  // Only literal colors are common enough to cache. Particle alphas vary
  // continuously, so their rgba() strings never enter this map.
  if(palette.size<512)palette.set(css,color);
  return color;
}

function writeColor(out,i,style,alpha){
  if(typeof style==='object'){
    out[i+4]=style.x; out[i+5]=style.y; out[i+6]=style.radius;
    out[i+7]=style.end[0]; out[i+11]=style.end[1]; out[i+15]=style.end[2];
    style=style.paint;
  }else{
    out[i+4]=out[i+5]=out[i+6]=0;
  }
  if(style.charCodeAt(0)===114 && style.startsWith('rgba(')){
    // Both Scenery.pal and Emergency.#color emit integer RGB and floating
    // alpha without spaces. Keep the latter at full precision.
    let p=5;
    for(let k=0;k<3;k++){
      let value=0;
      while(p<style.length){
        const digit=style.charCodeAt(p++)-48;
        if(digit===-4)break;
        if(digit<0||digit>9)throw new TypeError('Malformed RGB '+style);
        value=value*10+digit;
      }
      out[i+k]=min(255,value)*BYTE;
    }
    const a=Number(style.slice(p,-1));
    if(!Number.isFinite(a))throw new TypeError('Malformed alpha '+style);
    out[i+3]=min(1,max(0,a))*alpha;
  }else{
    const c=fixedColor(style);
    out[i]=(c>>>24)*BYTE; out[i+1]=(c>>16&255)*BYTE;
    out[i+2]=(c>>8&255)*BYTE; out[i+3]=(c&255)*BYTE*alpha;
  }
}

class Glow {
  constructor(x,y,radius){
    this.x=x; this.y=y; this.radius=radius; this.paint=null;
    this.end=new Float32Array(7);
  }
  addColorStop(offset,paint){
    if(offset===0)this.paint=paint;
    else if(offset===1){
      writeColor(this.end,0,paint,1);
      if(this.end[3]!==0)throw new Error('Expected a transparent gradient edge');
    }else throw new Error('Only two-stop radial glows are supported');
  }
}

class State {
  constructor(){
    this.a=this.d=1; this.b=this.c=this.e=this.f=0;
    this.ia=this.id=1; this.ib=this.ic=this.ie=this.iff=0;
    this.dirty=false; this.drawable=true;
    this.alpha=1; this.lineWidth=1;
    this.fill=this.stroke='#000';
    this.xa=this.xb=this.xc=this.ya=this.yb=this.yc=0;
    this.empty=false;
  }
  copy(s){
    this.a=s.a; this.b=s.b; this.c=s.c; this.d=s.d; this.e=s.e; this.f=s.f;
    this.ia=s.ia; this.ib=s.ib; this.ic=s.ic; this.id=s.id; this.ie=s.ie; this.iff=s.iff;
    this.dirty=s.dirty; this.drawable=s.drawable;
    this.alpha=s.alpha; this.lineWidth=s.lineWidth;
    this.fill=s.fill; this.stroke=s.stroke;
    this.xa=s.xa; this.xb=s.xb; this.xc=s.xc;
    this.ya=s.ya; this.yb=s.yb; this.yc=s.yc;
    this.empty=s.empty;
  }
  invert(){
    const det=this.a*this.d-this.b*this.c;
    this.dirty=false;
    this.drawable=abs(det)>1e-14;
    if(!this.drawable)return;
    this.ia=this.d/det; this.ib=-this.b/det; this.ic=-this.c/det; this.id=this.a/det;
    this.ie=-this.ia*this.e-this.ic*this.f; this.iff=-this.ib*this.e-this.id*this.f;
  }
}
const initial=new State();

module.exports=class Vector {
  constructor(){
    this.data=new Float32Array(MAX_SHAPES*32);
    this.points=new Float32Array(MAX_POINTS*2);
    this.stack=[new State()];
    this.path=new Float64Array(MAX_PATH*2*64);
    this.starts=new Uint32Array(64);
    this.reset();
  }
  reset(){
    this.count=this.pointCount=this.depth=0;
    this.state=this.stack[0]; this.state.copy(initial);
    this.beginPath();
  }
  save(){
    const dst=this.stack[++this.depth]??(this.stack[this.depth]=new State());
    dst.copy(this.state); this.state=dst;
  }
  restore(){
    if(!this.depth)throw new Error('Unbalanced village restore');
    this.state=this.stack[--this.depth];
  }
  get globalAlpha(){return this.state.alpha;}
  set globalAlpha(v){if(v>=0&&v<=1)this.state.alpha=v;}
  get fillStyle(){return this.state.fill;}
  set fillStyle(v){this.state.fill=v;}
  get strokeStyle(){return this.state.stroke;}
  set strokeStyle(v){this.state.stroke=v;}
  get lineWidth(){return this.state.lineWidth;}
  set lineWidth(v){if(v>0&&Number.isFinite(v))this.state.lineWidth=v;}
  set lineCap(v){if(v!=='round')throw new Error('Unsupported end cap '+v);}
  set lineJoin(v){if(v!=='round')throw new Error('Unsupported line join '+v);}
  createRadialGradient(x,y,r0,x1,y1,r1){
    if(r0!==0||x!==x1||y!==y1||r1<=0)throw new Error('Unsupported radial gradient');
    return new Glow(x,y,r1);
  }
  translate(x,y){
    const s=this.state;
    s.e+=s.a*x+s.c*y; s.f+=s.b*x+s.d*y; s.dirty=true;
  }
  scale(x,y){
    const s=this.state;
    s.a*=x;s.b*=x;s.c*=y;s.d*=y;s.dirty=true;
  }
  rotate(r){
    const s=this.state,u=cos(r),v=sin(r),a=s.a,b=s.b;
    s.a=a*u+s.c*v; s.b=b*u+s.d*v;
    s.c=s.c*u-a*v; s.d=s.d*u-b*v; s.dirty=true;
  }

  // Clip coordinates are fixed at clip time and survive later transforms.
  rect(x,y,w,h){
    this.rectX=x;this.rectY=y;this.rectW=w;this.rectH=h;
    this.shape=2;
  }
  clip(){
    if(this.shape!==2)throw new Error('Expected a rectangle for village clipping');
    const s=this.state;
    if(s.dirty)s.invert();
    if(!s.drawable||!this.rectW||!this.rectH){s.empty=true;return;}
    const rx=2/this.rectW,ry=2/this.rectH;
    let xa=s.ia*rx,xb=s.ic*rx,xc=(s.ie-this.rectX)*rx-1;
    let ya=s.ib*ry,yb=s.id*ry,yc=(s.iff-this.rectY)*ry-1;
    // Door and swimmer clips can coincide as someone goes home to change.
    if(s.xa||s.xb){
      if(s.xb||s.ya||xb||ya)throw new Error('Unsupported nested rotated clips');
      const left=max(-s.xc/s.xa-abs(1/s.xa),-xc/xa-abs(1/xa));
      const right=min(-s.xc/s.xa+abs(1/s.xa),-xc/xa+abs(1/xa));
      const top=max(-s.yc/s.yb-abs(1/s.yb),-yc/yb-abs(1/yb));
      const bottom=min(-s.yc/s.yb+abs(1/s.yb),-yc/yb+abs(1/yb));
      if(right<=left||bottom<=top){s.empty=true;return;}
      xa=2/(right-left); xc=-left*xa-1;
      yb=2/(bottom-top); yc=-top*yb-1;
    }
    s.xa=xa;s.xb=xb;s.xc=xc;s.ya=ya;s.yb=yb;s.yc=yc;
  }
  beginPath(){
    this.length=0;this.subpaths=0;this.shape=-1;this.closed=false;
  }
  closePath(){this.closed=true;}
  moveTo(x,y){
    if(this.subpaths>=this.starts.length)throw new RangeError('Too many village subpaths');
    this.starts[this.subpaths++]=this.length;
    this.path[this.length++]=x;this.path[this.length++]=y;
  }
  lineTo(x,y){
    if(!this.subpaths){this.moveTo(x,y);return;}
    if(this.length-this.starts[this.subpaths-1]>=MAX_PATH*2)throw new RangeError('Village path limit');
    this.path[this.length++]=x; this.path[this.length++]=y;
  }
  arc(x,y,r,start,end){this.ellipse(x,y,r,r,0,start,end);}
  ellipse(x,y,rx,ry,rotation,start,end){
    if(rx<=0||ry<=0)return;
    if(rotation!==0||end<start)throw new Error('Unsupported village ellipse');
    if(!this.length&&end-start>=TAU){
      this.shape=0;this.cx=x;this.cy=y;this.rx=rx;this.ry=ry;
      return;
    }
    const s=this.state;
    const radius=max(rx*(abs(s.a)+abs(s.b)),ry*(abs(s.c)+abs(s.d)));
    const n=max(2,ceil((end-start)*sqrt(radius/(8*ERROR))));
    for(let j=0;j<=n;j++){
      const a=start+(end-start)*j/n;
      this.lineTo(x+rx*cos(a),y+ry*sin(a));
    }
  }
  // The chord error is bounded by max|f''(t)|/(8*n*n). A cubic has
  // linearly varying second derivative, so inspect just the two ends.
  curvature(x,y){
    const s=this.state;
    return abs(s.a*x+s.c*y)+abs(s.b*x+s.d*y);
  }
  quadraticCurveTo(cx,cy,x,y){
    const x0=this.path[this.length-2],y0=this.path[this.length-1];
    const k=this.curvature(x0-2*cx+x,y0-2*cy+y);
    const n=max(1,ceil(sqrt(k/(4*ERROR))));
    for(let j=1;j<=n;j++){
      const t=j/n,u=1-t;
      this.lineTo(u*u*x0+2*u*t*cx+t*t*x,u*u*y0+2*u*t*cy+t*t*y);
    }
  }
  bezierCurveTo(x1,y1,x2,y2,x,y){
    const x0=this.path[this.length-2],y0=this.path[this.length-1];
    const k=max(this.curvature(x0-2*x1+x2,y0-2*y1+y2),this.curvature(x1-2*x2+x,y1-2*y2+y));
    const n=max(1,ceil(sqrt(.75*k/ERROR)));
    for(let j=1;j<=n;j++){
      const t=j/n,u=1-t, a=u*u*u, b=3*u*u*t, c=3*u*t*t, d=t*t*t;
      this.lineTo(a*x0+b*x1+c*x2+d*x,a*y0+b*y1+c*y2+d*y);
    }
  }

  fillRect(x,y,w,h){
    if(!w||!h)return;
    const cx=x+w*.5,cy=y+h*.5,rx=abs(w)*.5,ry=abs(h)*.5;
    this.emit(2,this.state.fill,0,cx,cy,rx,ry,cx,cy,rx,ry);
  }
  fill(){
    if(this.shape===2){
      this.fillRect(this.rectX,this.rectY,this.rectW,this.rectH);
      return;
    }
    this.paint(this.state.fill,0);
  }
  stroke(){this.paint(this.state.stroke,this.state.lineWidth*.5);}
  paint(style,half){
    if(this.shape===0){
      this.emit(half?1:0,style,half,this.cx,this.cy,this.rx,this.ry,
                this.cx,this.cy,this.rx,this.ry);
      return;
    }
    const p=this.path;
    for(let j=0;j<this.subpaths;j++){
      const first=this.starts[j];
      let end=j+1<this.subpaths?this.starts[j+1]:this.length;
      if(end-first<4)continue;
      const x=p[first],y=p[first+1];
      if(end-first===4){
        if(half){
          const a=p[first+2],b=p[first+3];
          this.emit(3,style,half,x,y,a,b,(x+a)*.5,(y+b)*.5,abs(a-x)*.5,abs(b-y)*.5);
        }
        continue;
      }
      // The shader closes filled contours, including fire paths whose
      // final Bezier ends at their starting point.
      if(!half&&p[end-2]===x&&p[end-1]===y)end-=2;
      if(end-first<6)continue;
      let left=x,right=x,top=y,bottom=y;
      for(let i=first+2;i<end;i+=2){
        left=min(left,p[i]); right=max(right,p[i]);
        top=min(top,p[i+1]); bottom=max(bottom,p[i+1]);
      }
      const close=half&&this.closed;
      const n=(end-first)/2+(close?1:0);
      if(n>MAX_PATH||this.pointCount+n>MAX_POINTS)throw new RangeError('Village point buffer full');
      if(this.emit(half?5:4,style,half,this.pointCount,n,0,0,
                   (left+right)*.5,(top+bottom)*.5,(right-left)*.5,(bottom-top)*.5)){
        let at=this.pointCount*2;
        for(let k=first;k<end;k++)this.points[at++]=p[k];
        if(close){this.points[at++]=x;this.points[at]=y;}
        this.pointCount+=n;
      }
    }
  }

  emit(kind,style,half,p0,p1,p2,p3,cx,cy,rx,ry){
    const s=this.state;
    if(s.empty||s.alpha<=0)return false;
    if(s.dirty)s.invert();
    if(!s.drawable)return false;
    const x=s.a*cx+s.c*cy+s.e,y=s.b*cx+s.d*cy+s.f;
    const dx=abs(s.a)*(rx+half)+abs(s.c)*(ry+half)+1.5;
    const dy=abs(s.b)*(rx+half)+abs(s.d)*(ry+half)+1.5;
    if(x+dx<=0||x-dx>=SIZE||y+dy<=0||y-dy>=SIZE)return false;
    if(this.count>=MAX_SHAPES)throw new RangeError('Village instance buffer full');
    const i=this.count*32,out=this.data;
    writeColor(out,i+16,style,s.alpha);
    if(out[i+19]<=0)return false;
    out[i]=max(0,x-dx);out[i+1]=max(0,y-dy);
    out[i+2]=min(SIZE,x+dx);out[i+3]=min(SIZE,y+dy);
    out[i+4]=s.ia; out[i+5]=s.ic; out[i+6]=s.ie; out[i+7]=kind;
    out[i+8]=s.ib; out[i+9]=s.id; out[i+10]=s.iff; out[i+11]=half;
    out[i+12]=p0; out[i+13]=p1; out[i+14]=p2; out[i+15]=p3;
    out[i+24]=s.xa; out[i+25]=s.xb; out[i+26]=s.xc;
    out[i+28]=s.ya; out[i+29]=s.yb; out[i+30]=s.yc;
    if(!out[i+22])out[i+23]=out[i+27]=out[i+31]=0;
    this.count++;
    return true;
  }
};
