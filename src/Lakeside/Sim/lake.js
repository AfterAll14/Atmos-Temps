// The sky, snowpack, lake and residents share a fixed-step clock.
// All paths are in 480 x 480 display coordinates, including the pointer.
const Scenery=(()=>{
const {PI,sin,cos,min,max,floor,abs,sqrt,exp,pow}=Math, tau=2*PI;
const sat=n=>max(0,min(n,1)), mix=(a,b,p)=>a+(b-a)*p;
const smooth=(a,b,x)=>{let p=sat((x-a)/(b-a));return p*p*(3-2*p)};
const wave=x=>sin(tau*x), mod=(x,m)=>((x%m)+m)%m;
function pal(a,b,c,k,h,alpha=1) {
  const channel=n=>Math.round(mix(mix(a>>n&255,b>>n&255,k),c>>n&255,h));
  return 'rgba('+channel(16)+','+channel(8)+','+channel(0)+','+alpha+')';
}
const ellipse=(g,c,x,y,r,v=r)=>{
  if(r<=0||v<=0)return;
  g.beginPath();g.ellipse(x,y,r,v,0,0,tau);g.fillStyle=c;g.fill();
};
const poly=(g,c,...xy)=>{
  g.beginPath();g.moveTo(xy[0],xy[1]);
  for(let i=2;i<xy.length;i+=2)g.lineTo(xy[i],xy[i+1]);
  g.closePath();g.fillStyle=c;g.fill();
};
function stroke(g,col,w,...xy){
  g.beginPath();g.moveTo(xy[0],xy[1]);
  for(let i=2;i<xy.length;i+=2)g.lineTo(xy[i],xy[i+1]);
  g.strokeStyle=col;g.lineWidth=w;g.stroke();
}
function fade(g,y,y2,...colors){
  let fill=g.createLinearGradient(0,y,0,y2);
  colors.forEach((c,i)=>fill.addColorStop(i/(colors.length-1),c));return fill;
}
function glow(g,x,y,r,c){
  let f=g.createRadialGradient(x,y,0,x,y,r);
  f.addColorStop(0,c);f.addColorStop(1,'rgba(0,0,0,0)');
  g.fillStyle=f;g.fillRect(x-r,y-r,2*r,2*r);
}
return class Scenery {
  constructor(){
    let seed=59;
    this.rand=()=>{seed=Math.imul(1664525,seed)+1013904223|0;return (seed>>>0)/4294967296};
    const R=this.rand;
    this.stars=Array.from({length:96},()=>[R()*380+50,R()*89,.4+R()*.7]);
    this.ridges=Array.from({length:2},(_,k)=>Array.from({length:14},(_,j)=>{
      let x=(j-1)*42+R()*27+16*k, width=44+R()*47;
      let y=72+R()*27-14*((x-240)/225)**2+17*k;
      if(x>310&&x<411)y=max(y,92);
      return [x,y,width];
    }));
    this.trees=Array.from({length:97},(_,i)=>[i*5,114-21*((i-48)/46)**2+5*wave(i/36),9+R()*18]);
    this.sand=Array.from({length:95},()=>[R()*480,183+R()*37,1+R()*2]);
    this.flecks=Array.from({length:106},()=>[R()*480,222+R()*38,4+R()*16]);
    this.fronds=Array.from({length:39},()=>{
      const x=70+R()*340;
      return [x,14+R()*22+((x-240)/150)**2*48,489-40*((x-240)/155)**2];
    });
    this.flakes=Array.from({length:152},(_,i)=>({x:R()*480,y:R()*251,z:R(),phase:R()*7,live:true}));
    this.fish=Array.from({length:14},(_,i)=>({x:mod(184-14*i-140*floor(i/7),550)-40,
      y:428+14*sin(i*2.2),dx:34,dy:0,dir:1,tail:R()*6,size:4+i%4}));
    this.food=[];this.splashes=[];this.hearts=[];this.fed=0;
    this.iceTiles=[];
    const pts=Array.from({length:4},(_,j)=>Array.from({length:20},(_,i)=>
      [i*28-22+16*R(),j*14+210+8*R()]));
    for(let j=0;j<3;j++)for(let i=0;i<19;i++){
      const verts=[pts[j][i],pts[j][i+1],pts[j+1][i+1],pts[j+1][i]];
      const x=verts.reduce((s,q)=>s+q[0],0)/4,y=verts.reduce((s,q)=>s+q[1],0)/4;
      this.iceTiles.push({x,y,verts,k:R()*.35+j*.1,spin:R()-.5});
    }
  }
  sky(g,w){
    const t=w.time,k=w.night,h=w.heat;
    const color=(a,b,c,alpha)=>pal(a,b,c,k,h,alpha);
    g.fillStyle=fade(g,0,147,color(0x022b63,0x05102e,0x27142c),color(0x087cb9,0x133f7e,0x872a3d),
      color(0x44cef3,0x538dd8,0xff693a),color(0xfff4cb,0xcfffff,0xffcd62));
    g.fillRect(0,0,480,160);
    g.save();
    if(k>.001){
      g.globalAlpha=k;
      const aurora=fade(g,17,85,'#56ffe000','#50fbd540','#65ffd79a');
      g.fillStyle=aurora;
      for(let i=0;i<155;i++){
        let x=i*3,y=62+10*wave(x/209-t/14)+6*wave(x/117+t/9);
        g.globalAlpha=k*(.62+.31*wave(i*.005-t/17)+.06*wave(i*.07-t/6));
        poly(g,aurora,x,y,x+3.3,y,x+13,13,x+10,13);
      }
      this.stars.forEach(([x,y,r],i)=>{
        g.globalAlpha=k*(.55+.42*sin(1.5*t+.31*i));
        ellipse(g,'#f6feff',x,y,r);
      });
    }
    g.globalAlpha=1;
    // Moon sets behind the ridge, sunrise moves in from behind the other peak.
    const moonY=69+52*smooth(.78,.15,k),sunY=69+53*smooth(.15,.79,k);
    const moonX=364+42*(1-k),sunX=365-64*k+6*sin(t*.072);
    glow(g,moonX,moonY,52,'#a1fcffc9');
    ellipse(g,'#fffde3',moonX,moonY,12.8);
    ellipse(g,'#90b8d857',moonX-5,moonY-5,3);
    ellipse(g,'#9fc1dc68',moonX-8,moonY,1.6);
    ellipse(g,'#a2cce968',moonX+4,moonY+6,2.2);
    glow(g,sunX,sunY,61,'#ffd367f0');
    for(let i=0;i<14;i++){
      const a=t*.12+i*tau/14;
      stroke(g,'#ffed9da6',1.7,sunX+cos(a)*16,sunY+sin(a)*16,sunX+cos(a)*21,sunY+sin(a)*21);
    }
    ellipse(g,'#ffda52',sunX,sunY,13);
    ellipse(g,'#fffde1',sunX,sunY-1,11.7);
    g.globalAlpha=(1-k)*(.83-.53*h);
    for(let i=0;i<7;i++){
      const x=mod(113*i+t*(5+i%3*2),628)-74,y=62+i%3*11+1.8*sin(.8*t+i);
      g.beginPath();g.ellipse(x,y,34,2.7,0,0,tau);
      for(let j=0;j<5;j++){
        const r=5+(j*3+i%3*2)%5;
        g.moveTo(x+13*j-22,y-2);g.ellipse(x+11*j-22,y-r*.44,10+j,r*.68,0,0,tau);
      }
      g.fillStyle=color(0xfffaea,0xceefff,0xffc686);g.fill();
    }
    g.restore();
    for(let j=0;j<2;j++){
      for(const [x,y,b] of this.ridges[j]){
        const r=152-y;
        const light=fade(g,y,152,color(0xc1eeef,0xcceeff,0xffbe7a),color(0x4da8bc,0x498bc6,0xbd4850));
        const shadow=fade(g,y,152,color(0x469bc4,0x629ed9,0xc85b56),color(0x247085,0x1f478a,0x5a2645));
        poly(g,light,x-b,152,x-b*.32,y+r*.27,x,y,x+b,152);
        poly(g,shadow,x,y,x+b*.28,y+r*.24,x+b,152,x-12,152,x+4,y+r*.45,x-6,y+.28*r,x+1,y+.18*r);
        const p=.68+.73*w.snow-.58*h;
        poly(g,'#f5ffffdb',x-b*.32*p,y+r*.27*p,x,y,x+b*.28*p,y+r*.24*p,x+5*p,y+r*.14*p,
             x+6*p,y+r*.25*p,x-2*p,y+r*.16*p,x-10*p,y+r*.3*p,x-11*p,y+r*.21*p);
      }
    }
    const pine=color(0x116460,0x235084,0x712439);
    for(const [x,y,r] of this.trees){
      poly(g,pine,x-8,150,x-6,y,x,y-r,x+6,y,x+8,150);
      if(w.snow>0)poly(g,'#b6e7ffb5',x-4*w.snow,y-r+.71*r*w.snow,x,y-r,x+2*w.snow,y-r+r*.44*w.snow,x,y-r+.33*r*w.snow);
    }
    g.save();g.globalAlpha=(1-k)*(1-h);
    for(let j=0;j<5;j++){
      const x=506-mod(t*34+j*21,540),y=69+4*sin(t*1.4+j)+6*sin(j*2.81+t*.42),p=2+3.2*sin(t*8+j*.4);
      g.beginPath();g.moveTo(x-6,y-p);g.quadraticCurveTo(x-2,y-p-1,x,y);g.quadraticCurveTo(x+2,y-p-1,x+6,y-p);
      g.strokeStyle='#093d61';g.lineWidth=1.3;g.stroke();
    }
    g.restore();
  }
  shore(g,w) {
    const t=w.time,s=w.snow,h=w.heat,ice=w.ice;
    const color=(a,b,c,alpha)=>pal(a,b,c,w.night,h,alpha);
    g.fillStyle=fade(g,150,181,color(0x726560,0x566581,0x652933),color(0xb49e83,0x93a1b6,0x9a5c59),color(0x836e5f,0x697595,0x69343a));
    g.fillRect(0,150,480,32);
    g.setLineDash([11,14]);stroke(g,'#fff9ddba',1.6,0,168,480,168);g.setLineDash([]);
    g.fillStyle=fade(g,181,221,color(0xf8ca75,0xdcb788,0xe69361),color(0xffe497,0xe5d49a,0xffbc75),color(0xf6ae57,0xcdaa81,0xee834c));
    g.fillRect(0,181,480,48);
    this.sand.forEach(([x,y,r],i)=>ellipse(g,i%3?'#9c503451':'#fff6da9c',x,y,r,.57));
    // Small irregular islands of snow have their own melt rates. Darker rims are wet sand.
    if(s>0){
      const road=fade(g,151,182,'#7caccf','#d4ecfa','#96cbe4');
      const cover=fade(g,181,221,'#bbd9f7','#fff','#d5f1ff');
      for(let k=0;k<2;k++){
        g.save();
        const y0=k?181:153,height=k?40:28;
        const depth=k?s:smooth(.1,.98,s);
        g.beginPath();g.rect(0,y0,480,height);g.clip();
        for(let p=0;p<2;p++){
          g.beginPath();
          // Sun first clears exposed sand. The road retains windrows on the kerbs.
          for(let j=0;j<2;j++){
            const start=y0+j*height,sign=j?-1:1;
            g.moveTo(j?0:480,start);
            for(let i=0;i<=480;i+=3){
              const x=j?i:480-i;
              const z=x+83*k+301*j;
              const wav=.16*sin(z/27)+.09*sin(z/9)+.044*sin(z/3.3)+.036*sin(z/2.15);
              const rim=(k?(j?1.66:.94):1.17)*depth-(k&&j?1.22:.22)+wav+.27*smooth(.73,1,depth);
              const q=sat(rim)*smooth(.015,.26,depth);
              g.lineTo(x,start+sign*(height*(k?1:.86)*q+3.2*(1-p)*smooth(0,.12,q)));
            }
            g.lineTo(j?480:0,start);g.closePath();
          }
          for(let i=0;i<11;i++){
            const x=12+45*i+18*sin(21*i+3*k),y=y0+height*(.54+.29*sin(i*7.51+k));
            const a=smooth(.17+.14*sin(2.41*i),.81+.07*sin(4.4*i),depth);
            if(a<.01)continue;
            for(let j=0;j<4;j++){
              const u=a*(9+6*sin(i*8+j*4)+3*(1-p)),v=a*(6+2*cos(i*13+j)+1.4*(1-p));
              const cx=x+a*(j-2)*8,cy=y+2*sin(i*5+j*2);
              g.moveTo(cx+u,cy);g.ellipse(cx,cy,u,v,0,0,tau);
            }
          }
          g.fillStyle=p?(k?cover:road):(k?'#9669497d':'#3f507677');g.fill();
        }
        g.restore();
      }
      for(let i=0;i<27;i++)ellipse(g,'#f1faff',19*i,182,(22+3*sin(i*3))*s,(5+2*sin(i*4))*s);
      this.sand.forEach(([x,y,r],i)=>{if(i%4===0)ellipse(g,'#619ed138',x,y,r*s,s*.62)});
    }
    const edge=pal(0xffdaae,0xf9ffff,0xe49368,s,h);
    stroke(g,edge,2.2,0,158,480,158);stroke(g,edge,1.6,0,180,480,180);
    const waveY=x=>215+(1-ice)*(1.6*sin(x/23+t*1.75)+1.24*sin(x/11-2.5*t)+.44*sin(x/3.8+t*1.4));
    const end=color(0x032143,0x072d56,0x191932);
    const water=fade(g,212,289,color(0x00b8c4,0x0e93c3,0xeb7455),color(0x0dd1d7,0x2daccb,0xd05548),
      color(0x028bc3,0x177bbb,0xa24153),color(0x084472,0x174c87,0x482342),end);
    for(let j=0;j<2;j++){
      g.beginPath();g.moveTo(0,290);
      for(let x=0;x<=480;x+=4)g.lineTo(x,waveY(x)+j*3);
      g.lineTo(480,290);g.fillStyle=j?water:'#fffde8de';g.fill();
    }
    g.fillStyle=fade(g,289,480,end,color(0x00132c,0x04142c,0x160f26),color(0x001528,0x031a33,0x190d22),color(0x004568,0x074263,0x542138));
    g.fillRect(0,289,480,192);
    if(ice>.0001){
      const melt=1-ice;
      const frosted=fade(g,214,277,'#94d8f3','#bdf3ff','#80cdea','#20659e');
      g.save();g.beginPath();
      // An unbroken ice edge recedes from the deep side. Chunks detach and drift.
      g.moveTo(0,215);g.lineTo(480,215);
      for(let x=480;x>=0;x-=4){
        let ed=51+4*sin(.09*x)+2*sin(.234*x);
        g.lineTo(x,215+ed*smooth(.14,.99,ice+.045*sin(.064*x)));
      }
      g.closePath();
      for(const tile of this.iceTiles){
        const p=smooth(tile.k-.04,tile.k+.46,ice);
        if(p<=.01)continue;
        const scale=.98*p, angle=tile.spin*(1-p), ca=cos(angle)*scale,sa=sin(angle)*scale;
        const dx=(1-p)*(13+4*sin(.93*t+tile.y)),dy=(1-p)*(3+2*tile.spin+sin(1.4*t+tile.x));
        tile.verts.forEach(([a,b],i)=>{
          const x=tile.x+dx+(a-tile.x)*ca-(b-tile.y)*sa,y=tile.y+dy+(a-tile.x)*sa+(b-tile.y)*ca;
          if(i)g.lineTo(x,y);else g.moveTo(x,y);
        });
        g.closePath();
      }
      g.clip();g.fillStyle=frosted;g.fillRect(0,215,480,39);
      g.fillStyle=fade(g,253,268,'#69b6e1','#377bb600');g.fillRect(0,253,480,16);
      for(let i=0;i<=20;i++)poly(g,'#ffffff40',i*25,219,i*25+10+5*sin(i*4),219,i*25-39,251,i*25-50,251);
      for(let i=0;i<8;i++){
        let x=i*68;
        stroke(g,'#f1fcff9c',1.15,x,219,x+24,224,x+16,228,x+36,234,x+22,241);
        stroke(g,'#d0f8ff92',1.1,x+36,234,x+49,232,x+55,234);
      }
      g.restore();
      for(let i=0;i<21;i++)ellipse(g,'#edfaff',24*i,215,ice*(21+6*sin(i*5)),ice*(3+sin(i*2)));
    }
    g.save();
    const sunline=color(0xfffffe,0xf3ffff,0xffce68);
    this.flecks.forEach(([x,y,r],i)=>{
      let q=.5+.5*sin(2.26*t+.7*i),u=x+4*sin(t*1.23+i*.71),v=y+sin(t*2+i*.19);
      g.globalAlpha=q*(.49+.2*h);
      stroke(g,i%3?sunline:'#fff',i%5?1:1.8,u,v,u+r*q,v);
    });
    g.restore();
    const ray=fade(g,245,339,color(0xd7faff,0xcceeff,0xff944c,.1),'#87dfff00');
    for(let i=0;i<14;i++){
      let x=42*i+7*sin(t*1.3+i*2);
      poly(g,ray,x,245,x+16,245,x-42,345,x-93,345);
    }
    this.underwater(g,w);
  }
  street(g,w) {
    const s=w.snow;
    for(const x of [59,168,286,402]){
      ellipse(g,'#1516365b',x,158,7,1.5);
      stroke(g,'#272137',2.2,x,158,x,139);
      ellipse(g,'#302537',x,157,2.4,1.7);
      poly(g,'#272137',x-4,136,x,132,x+4,136,x+2,143,x-2,143);
      stroke(g,'#ffeda8',3,x,136,x,141);
      glow(g,x,139,10,pal(0xffbd31,0xffbd31,0xffbd31,0,0,.66*max(w.night,w.heat)));
      ellipse(g,'#f8ffff',x,134,3.5*s,1.6*s);
    }
    for(let j=0;j<4;j++){
      const x=[19,47,461,444][j],h=j%2?27:43;
      ellipse(g,'#29153560',x,157,13,2.4);
      stroke(g,'#272137',2,x,142,x,157);
      for(let k=0;k<3;k++){
        const y=153-k*h*.21,r=h*(.35-.07*k);
        poly(g,pal(0x034b4d,0x143d63,0x392536,s,w.heat),x-r,y,x,y-h*.54,x+r,y);
        poly(g,pal(0x168668,0x227396,0x753d3a,s,w.heat),x-r,y,x,y-h*.54,x-1,y-4);
        if(s>0)poly(g,'#edfcff',x-r*.79*s,y-h*(.54-.44*s),x,y-h*.54,x+r*.74*s,y-h*(.54-.4*s),x+s,y-h*(.54-.34*s),x-4*s,y-h*(.54-.43*s));
      }
    }
  }
  snowman(g,w) {
    const p=smooth(.15,.94,w.snow),m=smooth(.15,1,p);
    const x=237;
    g.save();g.translate(x,209);
    ellipse(g,'#53729641',0,0,15*p,3*p);
    ellipse(g,'#61bddd94',0,0,17*4*p*(1-p),3*4*p*(1-p));
    if(p>0){
      const y=-8*p,top=y-11*m;
      stroke(g,'#703434',2*p,-14*p,y-9*p,-6*p,y-4*p);
      stroke(g,'#703434',2*p,6*p,y-4*p,15*p,y-10*p);
      ellipse(g,'#83afd6',0,y+1,10*sqrt(p),9*p);
      ellipse(g,'white',0,y,9*sqrt(p),8*p);
      ellipse(g,'#1a2536',0,-4*p,p);ellipse(g,'#1a2536',0,-8*p,p);
      if(m>.001){
        g.translate(0,top);g.rotate((1-m)*.47);g.scale(sqrt(m),m);
        ellipse(g,'#90bbe0',0,0,8);ellipse(g,'white',0,-.4,7.4);
        stroke(g,'#f84046',3,-6,6,6,6,12,7+1.7*sin(w.time*2.3));
        ellipse(g,'#1c223c',-3,0,1,1.1);ellipse(g,'#1c223c',3,0,1,1.1);
        poly(g,'#ff7315',-1,0,8,1,0,3);
      }
      g.restore();
      g.save();
      const a=smooth(.11,.44,w.snow);
      g.translate(x+(1-m)*11,209+top-5*m);g.rotate((1-m)*.9);g.scale(a,a);
      g.fillStyle='#1a2536';g.fillRect(-5,-8,10,8);
      stroke(g,'#1a2536',2.5,-8,0,8,0);g.fillStyle='#ffbe27';g.fillRect(-5,-4,10,2);
    }
    g.restore();
  }
  feed(x) {
    for(let i=0;i<6;i++)this.food.push({x:x+this.rand()*13-6,y:413+this.rand()*4,dx:(this.rand()-.5)*18,dy:6+this.rand()*5,age:0});
    if(this.food.length>30)this.food.splice(0,this.food.length-30);
  }
  step(dt,w){
    const R=this.rand;
    for(const f of this.flakes) {
      f.y+=dt*(25+28*f.z);f.x+=dt*(6+11*sin(w.time*.93+f.phase));
      if(f.y>=256){
        f.y=0;f.x=R()*480-28;
        f.live=R()<w.flurry;
      }
    }
    for(const f of this.food){f.age+=dt;f.x+=f.dx*dt;f.y+=f.dy*dt;}
    this.food=this.food.filter(f=>f.y<468&&f.age<6);
    for(const h of this.hearts)h.age+=dt;
    this.hearts=this.hearts.filter(h=>h.age<1.25);
    this.fish.forEach((f,i)=>{
      let tx=40+42*w.heat-10*w.night,ty=(429+sin(i*2.18+w.time*.93)*10+5*sin(2.1*w.time+i)-f.y)*2;
      let closest=140,chosen=null;
      for(const q of this.food){
        let d=Math.hypot(q.x-f.x,q.y-f.y);
        if(d<closest){chosen=q;closest=d;}
      }
      if(chosen){
        if(closest<7){
          this.food.splice(this.food.indexOf(chosen),1);this.fed++;
          this.hearts.push({x:f.x,y:f.y,age:0});
        }else{
          tx=100*(chosen.x-f.x)/closest;ty=100*(chosen.y-f.y)/closest;
        }
      }
      f.dx+=(tx-f.dx)*(1-exp(-dt*6));f.dy+=(ty-f.dy)*(1-exp(-dt*6));
      f.x=mod(f.x+dt*f.dx+30,540)-30;
      f.y+=dt*f.dy;f.tail+=dt*(5+abs(f.dx)*.06);
      if(abs(f.dx)>6)f.dir=Math.sign(f.dx);
    });
  }
  underwater(g,w){
    const t=w.time;
    g.save();
    for(let i=0;i<47;i++){
      let x=240+sin(2.49*i)*217+8*sin(t*.74+2.3*i),q=mod(t*(1+i%2)/12+.217*i,1);
      g.beginPath();g.arc(x,474-q*200,1+i%7*.47,0,tau);
      g.strokeStyle=pal(0x93faff,0x93faff,0xff9567,w.night,w.heat,.34*sin(PI*q));
      g.lineWidth=1;g.stroke();
    }
    const col=pal(0x45eced,0x8ddbf5,0xff8c61,w.night,w.heat,.63);
    for(const f of this.fish){
      g.save();g.translate(f.x,f.y);g.scale(f.dir*min(abs(f.dx)/22+.18,1),1);
      g.rotate(Math.atan2(f.dy,abs(f.dx)+13)*.72);
      const r=f.size,tail=4+2*sin(f.tail);
      ellipse(g,col,0,0,r,r*.46);
      poly(g,col,-r+2,0,-r-tail,-3.6,-r-tail,3.6);
      ellipse(g,'#022e48',r*.54,-.45,.9);
      g.restore();
    }
    for(const f of this.food)ellipse(g,'#ffce72',f.x,f.y,1.85,1.4);
    for(const heart of this.hearts){
      const a=heart.age;
      g.save();g.translate(heart.x+3*sin(a*6),heart.y-16*a);g.globalAlpha=1-smooth(.5,1.25,a);
      poly(g,'#ff6181',0,3,-4,-1,-4,-3,-2,-4,0,-2,2,-4,4,-3,4,-1);
      g.restore();
    }
    g.strokeStyle=pal(0x02172d,0x02172d,0x180e21,w.night,w.heat);
    g.lineWidth=3.2;
    g.beginPath();
    this.fronds.forEach(([x,h,y],i)=>{
      const sway=sin(t*.96+i*.37)*8;
      g.moveTo(x,y);g.bezierCurveTo(x-10,y-h*.42,x+sway+5,y-h*.7,x+sway,y-h);
    });g.stroke();g.restore();
  }
  flakesDraw(g,w){
    if(w.flurry<.001)return;
    g.save();
    for(const f of this.flakes)if(f.live){
      const r=.55+f.z*1.06;
      g.globalAlpha=.89*w.flurry*smooth(0,22,f.y)*smooth(249,217,f.y);
      ellipse(g,'#fff',f.x,f.y,r);
      if(f.z>.94){ellipse(g,'#ffffff99',f.x,f.y,.5,r+1.7);ellipse(g,'#ffffff99',f.x,f.y,r+1.7,.5);}
    }g.restore();
  }
}
})();
