// All residents live in the same world. Movement, changing clothes, using a prop
// and taking shelter are independent of the render clock and never reset the cast.
class Residents {
  constructor() {
    this.time=0;
    this.goal='winter';
    this.alarm=false;
    this.people=[];
    this.alarmTime=0;
    this.ball=null;
    this.server=0;
    this.nextServe=.65;
    this.powder=[];
    // house, winter starting position, summer/winter activity
    const homes=[
      [121,148,208,'toss','#f43942'],[318,324,208,'toss','#00b495'],
      [91,78,239,'lake','#ff3d89'],[229,240,239,'lake','#ffb219'],[420,400,239,'lake','#126adf'],
      [34,58,170,'towel','#f55a26'],[429,383,173,'towel','#784ed8'],
      [185,177,177,'dog','#216bd6'],[302,305,165,'walk','#e03f55']
    ];
    homes.forEach(([home,x,y,job,color],id)=>{
      const p={
        id,home,x,y,job,color,
        skin:['#ffbc82','#b86942','#f9d5a0','#d58c5c','#fdb784','#ffd1a1'][id%6],
        hair:['#763218','#351e28','#bc5417','#2a1732','#60312a','#e88323'][id%6],
        cold:true,state:'outside',delay:0,inside:0,depth:0,door:0,
        dir:id%2?-1:1,face:id%2?-1:1,gait:id*.91,clock:id*1.72,walk:0,
        reach:0,duck:0,lie:0,gear:0,swim:0,skate:job==='lake'?1:0,run:0,
        ready:false,turn:id%2?1:-1,pause:0,trail:[],record:0,
        beachX:id===5?78:401,alarmDelay:0,blink:1+id*.38,hop:0
      };
      if(job==='lake') {
        const pos=this.lakePosition(p);
        p.x=pos.x;p.y=pos.y;
      }
      this.people.push(p);
    });
    this.dog={x:157,y:177,dir:-1,step:0};
  }

  static ramp(x){x=Math.min(1,Math.max(0,x));return x*x*(3-2*x)}
  static toward(x,y,d){return x+Math.sign(y-x)*Math.min(d,Math.abs(y-x))}
  static mix(a,b,t){return a+(b-a)*t}

  lakePosition(p) {
    const middle=p.id===3, angle=p.clock;
    return {
      x:80+(p.id-2)*160+Math.sin(angle)*(p.cold?65:middle?68:44),
      y:p.cold?239+9*Math.sin(angle*2):(middle?233:245)+3*Math.sin(2*angle)
    };
  }

  // Choose destinations, never assign a new position when weather changes.
  outing(p,w,dt) {
    const S=Residents.ramp;
    if(p.job==='lake') {
      const legal=p.cold?w.ice>.72:w.ice<.34;
      if(!legal)return [p.home+7,214,44];
      const q=this.lakePosition(p);
      if(Math.hypot(q.x-p.x,q.y-p.y)<8)
        p.clock+=dt*(p.cold?1.02+p.id*.025:p.id===3 ? 0.59:.47);
      return [q.x,q.y,p.cold?86:52];
    }
    if(p.job==='toss') {
      const x=(p.id===0?(p.cold?148:174):(p.cold?324:294));
      const y=p.cold?208:211;
      p.ready=Math.hypot(x-p.x,y-p.y)<1.8 && (p.cold?w.snow>.29:w.snow<.45);
      if(p.ready)p.dir=p.id?-1:1;
      return [x,y,48];
    }
    if(p.job==='towel'&&!p.cold) {
      p.ready=Math.hypot(p.x-p.beachX,p.y-207)<1 && w.snow<.24;
      if(p.ready)p.dir=1;
      return [p.beachX,207,43];
    }
    // The walkers stop now and then, with the dog's owner taking a longer route.
    const [a,b,y,v]=p.id===5?[23,108,164,21]:p.id===6?[358,453,175,27]:
      p.id===7?[90,280,177,35]:[249,407,164,29];
    const x=p.turn>0?b:a;
    if(Math.hypot(p.x-x,p.y-y)<1) {
      if(!p.pause)p.pause=.32+.54*S(.5+.5*Math.sin(this.time*1.9+p.id));
      p.pause=Math.max(0,p.pause-dt);
      if(!p.pause)p.turn*=-1;
    }
    return [x,y,v];
  }

  step(dt,w) {
    this.time+=dt;
    const alarm=!!w.alarm,goal=w.goal==='winter'?'winter':'beach';
    const cold=goal==='winter',T=Residents.toward,S=Residents.ramp;
    const change=goal!==this.goal;
    this.alarmTime=alarm?this.alarmTime+dt:0;
    for(const p of this.people) {
      const i=p.id;
      if(change||(!alarm&&this.alarm))
        p.delay=p.job==='lake' ? 0.12+.22*(i-2):.38+((i*7)%9)*.185;
      if(alarm&&!this.alarm) p.alarmDelay=.035+(i*5%9)*.034;
      p.delay=Math.max(0,p.delay-dt);
      p.alarmDelay=Math.max(0,p.alarmDelay-dt);
      p.blink-=dt;
      if(p.blink<-.12)p.blink=2.8+1.6*Math.sin(this.time+i);
      const changeNow=p.cold!==cold && p.delay<=0;
      const flee=alarm && p.alarmDelay<=0;
      const prevX=p.x,prevY=p.y;
      p.ready=false;
      let tx=p.x,ty=p.y,speed=0;
      let doorOpen=false;
      if(p.state==='inside') {
        p.inside=Math.max(0,p.inside-dt);
        // The first residents can still leave before the engines reach their
        // houses. Anyone still inside once the lane is busy waits for the crew.
        const clearBy=p.home<60 ? 0.23:p.home<130 ? 0.65:p.home>400 ? 0.74:1.1;
        if(!alarm||this.alarmTime+p.inside<clearBy) {
          doorOpen=p.inside<.29;
          if(p.inside<=0){
            p.cold=cold;
            p.state='emerging';
            p.dir=p.home<240?1:-1;
          }
        }
      } else if(p.state==='entering'||p.state==='emerging') {
        doorOpen=true;
        if(!alarm){
          if(changeNow)p.state='entering';
          else if(p.cold===cold)p.state='emerging';
        }
        p.depth=T(p.depth,p.state==='entering'?1:0,dt*2.15);
        if(p.depth===1){
          p.state='inside';p.inside=.84+((i*13)%8)*.106;
        } else if(p.depth===0)p.state='outside';
      } else if(flee) {
        // Scatter out of the fire crews' lane, wade at the edges and wave for help.
        const side=p.home<240?-1:1,slot=[1,1,0,4,0,2,2,3,3][i];
        const safe=[247,211,228,215,241][slot];
        // Keep separate refuges on the narrow beach if the pond is frozen.
        const frozen=S((w.ice-.15)/.18);
        tx=240+side*(Residents.mix([208,205,165,96,119][slot],215-slot*40,frozen)
          +13*Math.sin(this.time*(1.48+i*.09)+i));
        ty=Residents.mix(safe,210+(slot%2)*6,frozen)+2.35*Math.sin(this.time*3.1+i);
        if(p.y<196){ty=204;tx=p.x+side*13}
        speed=83+4*(i%4);
      } else if(changeNow) {
        // Reach the kerb before entering the assigned doorway.
        const dist=Math.hypot(p.home-p.x,p.y-154);
        tx=p.home;ty=p.y>183&&Math.abs(p.home-p.x)>12?180:154;
        speed=p.job==='lake'?60:47+2*(i%3);
        if(dist<21)doorOpen=true;
        if(dist<.2)p.state='entering';
      } else {
        [tx,ty,speed]=this.outing(p,w,dt);
      }

      const settle=p.job==='towel'&&p.ready&&!p.cold;
      p.lie=T(p.lie,settle&&p.gear>.85?1:0,dt*(flee?4.7:2.05));
      if(settle||p.lie<=.15)p.gear=T(p.gear,settle?1:0,dt*(flee?5.8:1.48));
      if(p.gear>.01||p.lie>0)speed=0;
      p.door=T(p.door,doorOpen?1:0,dt*4.6);

      const dx=tx-p.x,dy=ty-p.y,d=Math.hypot(dx,dy);
      if(speed&&d>0) {
        const f=Math.min(1,dt*speed/d);
        p.x+=dx*f;p.y+=dy*f;
        if(Math.abs(dx)>dt*5&&!p.ready)p.dir=Math.sign(dx);
      }
      const distance=Math.hypot(p.x-prevX,p.y-prevY);
      const move=Math.min(1,distance/(dt*18+1e-8));
      const inLake=S((p.y-217)/12);
      const skating=w.ice>.72&&p.cold && !flee;
      p.skate=w.ice>.72?T(p.skate,skating?inLake:0,dt*5):0;
      p.swim=w.ice<.34?T(p.swim,inLake,dt*5):0;
      p.hop=p.skate*S((Math.sin(p.clock*2+i*1.4)-.86)/.14);
      // People's legs and arms ease into new poses; there is no sprite or pose swap.
      p.walk=T(p.walk,move,dt*5);
      p.run=T(p.run,flee?1:0,dt*4.2);
      p.face=T(p.face,p.dir,dt*8.5);
      p.gait+=dt*(p.run>0?11.8:p.skate>.35?5.4:p.swim>.35?6:3.2+4*move);
      if(p.skate>.55&&p.hop<.15&&distance>.1&&w.ice>.72) {
        if((p.record-=dt)<=0) {
          p.trail.push([p.x,p.y,this.time]);p.record=.031;
        }
      }
      while(p.trail.length&&this.time-p.trail[0][2]>.53)p.trail.shift();
    }

    const owner=this.people[7],dog=this.dog;
    const room=Residents.ramp((owner.y-154)/15);
    const x=owner.x+owner.dir*19*room,y=owner.y+1;
    const d=Math.hypot(x-dog.x,y-dog.y);
    if(d>.01) {
      const f=Math.min(1,dt*(owner.run?140:93)/d);
      dog.x+=(x-dog.x)*f;dog.y+=(y-dog.y)*f;
      if(Math.abs(x-dog.x)>.15)dog.dir=Math.sign(x-dog.x);
      dog.step+=f*d*.35;
    }
    this.playBall(dt,w);
    this.goal=goal;this.alarm=alarm;
  }

  playBall(dt,w) {
    const pair=this.people;
    const together=pair[0].ready&&pair[1].ready&&!w.alarm&&pair[0].cold===pair[1].cold;
    for(let j=0;j<2;j++){
      pair[j].reach=Residents.toward(pair[j].reach,0,dt*4.8);
      pair[j].duck=Residents.toward(pair[j].duck,0,dt*3.2);
    }
    if(!this.ball&&together) {
      this.nextServe-=dt;
      if(this.nextServe<.32)pair[this.server].reach=Residents.ramp(1-this.nextServe/.32);
      if(this.nextServe<=0){
        const a=pair[this.server],b=pair[1-this.server];
        this.ball={cold:a.cold,from:a.x+a.dir*8,to:b.x+b.dir*8,
          y:a.y-(a.cold?21:29),age:0,duration:a.cold?1.04:1.47,dir:a.dir};
      }
    }
    const b=this.ball;
    if(b) {
      b.age+=dt;
      const f=Math.min(1,b.age/b.duration);
      b.x=b.from+(b.to-b.from)*f;
      b.h=b.y-(b.cold?97:117)*f*(1-f);
      const recv=pair[1-this.server];
      if(!b.cold&&together&&f>.79)recv.reach=Residents.ramp((f-.79)/.21);
      if(f===1) {
        if(b.cold){
          if(together)recv.duck=1;
          for(let j=0;j<13;j++)this.powder.push({x:b.x,y:b.h,vx:(j-6)*5,vy:-23-35*Math.abs(Math.sin(j*1.9)),life:.49});
        }
        if(together||b.cold) {
          this.ball=null;this.server=1-this.server;
          this.nextServe=b.cold ? 0.82:0;
        }else{
          b.drop=(b.drop||0)+dt;
          b.h+=Math.min(19,b.drop*b.drop*210);b.x+=b.dir*b.drop*38;
          if(b.drop>.61)this.ball=null;
        }
      }
    }
    for(const q of this.powder){
      q.life-=dt;q.x+=dt*q.vx;q.y+=dt*q.vy;q.vy+=dt*192;
    }
    while(this.powder.length&&this.powder[0].life<=0)this.powder.shift();
  }

  draw(g,w) {
    const C='#fff7dd',B='#28213a',W='#fff',R='#fa3841',Y='#ffbe15';
    const S=Residents.ramp,M=Residents.mix,t=this.time;
    g.save();
    g.lineCap='round';g.lineJoin='round';
    function dot(c,x,y,width,height=width){
      g.fillStyle=c;g.beginPath();g.ellipse(x,y,width*.5,height*.5,0,0,Math.PI*2);g.fill();
    }
    function rect(c,x,y,width,height){
      g.fillStyle=c;g.fillRect(x,y,width,height);
    }
    function line(c,size,x,y,x2,y2){
      g.strokeStyle=c;g.lineWidth=size;g.beginPath();g.moveTo(x,y);g.lineTo(x2,y2);g.stroke();
    }
    function tri(c,x,y,a,b,u,v){
      g.fillStyle=c;g.beginPath();g.moveTo(x,y);g.lineTo(a,b);g.lineTo(u,v);g.closePath();g.fill();
    }
    function shadow(x,y,width){dot('#291b3d42',x,y,width,width*.23)}
    function clip(x,y,width,height){
      g.beginPath();g.rect(x,y,width,height);g.clip();
    }

    // The jamb occludes each resident as they cross the threshold.
    for(const p of this.people){
      if(p.door<=0)continue;
      const x=p.home,k=S(p.door)*(1-S((p.depth-.28)/.72));
      if(k<.001)continue;
      const light=g.createRadialGradient(x,150,0,x,150,17);
      light.addColorStop(0,'#ffdc7eca');light.addColorStop(1,'#ffcf5300');
      dot(light,x,150,32*k,32*k);
      tri('#ffd27660',x-5*k,153,x+5*k,153,x+12*k,153+9*k);
      tri('#ffd27660',x-5*k,153,x-10*k,153+9*k,x+12*k,153+9*k);
      rect('#4f261c',x-5.8,137,11.6*k,17);
      rect('#ffb02f',x-5.1,138,10.2*k,15);
      rect('#ffe58c',x-4.8,139,9*k,13.8);
      line('#74351c',1.3,x-5.1+10*k,138,x-5.1+10*k,153);
      rect('#fff6cb',x-5.4,153,10.8*k,1.4);
      // A foreshortened leaf swings across the glowing opening.
      const edge=x+5-9.5*(1-k),rise=Math.sin(k*1.57)*2.4;
      if(k>.08&&k<.98){
        tri('#8e4326',x+5,137,edge,137+rise,edge,154+rise);
        tri('#8e4326',x+5,137,x+5,154,edge,154+rise);
        dot(Y,edge+1.2,147+rise,1.45);
      }
    }
    if(w.ice>.72){
      for(const p of this.people){
        for(let j=1;j<p.trail.length;j++){
          const a=p.trail[j-1],b=p.trail[j];
          if(b[2]-a[2]>.065)continue;
          g.globalAlpha=S(1-(t-b[2])/.53);
          line('#5b9fcc',1.25,a[0],a[1],b[0],b[1]);
          line(W,1.3,a[0],a[1]+1.25,b[0],b[1]+1.25);
          if(j%4===0)dot(W,a[0],a[1]-1.4,1.7);
        }
      }
      g.globalAlpha=1;
    }

    function umbrella(p){
      const k=S(p.gear),c=p.id===5?R:'#1b66e2';
      if(k<=.001)return;
      g.save();g.translate(p.beachX,207);
      g.save();g.rotate(-.115);
      // The towel unrolls before the ribs of the parasol spring open.
      const rug=S(p.gear*1.55);
      clip(-23,-6,46*rug,14);
      rect(C,-23,-6,46,14);
      for(let j=0;j<8;j++)rect(c,-21+j*5.8,-6,3,14);
      g.restore();
      g.translate(-14,-2);
      shadow(0,0,43*k);
      const height=7+17*k;
      line('#99502e',2.2,0,0,-3*k,-height);
      g.translate(-3*k,-height);
      g.rotate(-.115+.035*Math.sin(t*1.7+p.id));
      g.scale(.08+.92*S((p.gear-.22)/.78),.54+.46*k);
      dot('#6e2b224c',0,.7,45,7);
      for(const radius of [23,13,5]){
        g.fillStyle=radius===13?C:c;
        g.beginPath();g.ellipse(0,0,radius,10+2*k,0,Math.PI,2*Math.PI);g.fill();
      }
      for(let j=-2;j<=2;j++)dot(j%2?C:c,9*j,0,9.4,5.8);
      dot(Y,0,-12,4);g.restore();
    }

    function head(p,x,y){
      const {skin,hair,cold,id,color}=p,shades=p.lie>.62||p.swim>.65&&p.id!==3&&p.run<.45;
      const cap=!cold&&(p.id%4===0||p.id===3);
      g.save();g.translate(x,y);g.rotate(-p.lie*.29-p.reach*.24+.12*p.hop);
      if(id%3===1&&!cold)dot(hair,-4.7,-2.1,4.9,5.5);
      dot(hair,-.35,-.75,10.65,10.4);
      dot(skin,-4.4,.56,2.6,2.8);dot(skin,.4,.4,9.35,8.6);
      if(cold||cap){
        dot(color,-.3,-3.4,10.55,6.45);
        if(cold){
          dot('#dba66b',-1.7,-6.8,4.7);
          dot(C,-1.7,-7.1,4.1);
          line(C,2.35,-4.7,-1.7,4.6,-2.2);
        }else line(color,2.2,-4.4,-2,6.5,-2.5);
      }else{
        dot(hair,-1.6,-3.4,6.4,4.6);
        tri(hair,-4,-3,-3,1.2,.6,-3);
        if(id%3===1)dot(Y,-4,-4,2.45);
      }
      if(shades){
        line(B,1.2,-4.4,0,4.4,0);
        dot(B,-1,.55,3.6,3.25);dot(B,3.1,.55,3.5,3.25);
        line(W,.7,-1.9,.6,-1.2,-.15);
      }else{
        const eye=(p.blink<0||p.duck>.52) ? 0.6:2.28;
        dot(B,-.65,.3,1.55,eye);dot(B,3.1,.3,1.55,eye);
        dot('#ff6f55bd',-2.3,1.6,2,1.15);
      }
      if(p.run>.25){
        dot(B,1.3,2.85,2.6,2.78);dot(R,1.3,3.6,1.6,1);
        line(W,1.25,-5,-2,-8,-5-Math.sin(p.gait));
        dot('#61dffd',-6,.6,2.3,3);
      }else line('#903733',1,.65,2.8,2.1,2.55);
      g.restore();
    }

    const dog=this.dog;
    function puppy(p){
      const k=S((p.y-154)/14);
      if(k<.01||p.state==='inside')return;
      const x=dog.x,y=dog.y,step=Math.sin(dog.step);
      g.strokeStyle='#512921';g.lineWidth=1.18;g.beginPath();
      g.moveTo(p.x+3*p.face,p.y-8);
      g.quadraticCurveTo((p.x+x)/2,p.y-1,x,y-5);g.stroke();
      g.save();g.translate(x,y);g.scale(dog.dir*k,k);
      shadow(0,0,13);
      line('#ce712d',2,-4,-4,-8,-7+Math.sin(t*11)*2);
      for(const j of [-1,1])line('#974121',2,3*j,-3,(3+step*1.8)*j,0);
      dot('#d87527',0,-4,12,6);
      dot(C,2.9,-4,5);line(R,2,1,-6,4,-5);
      tri('#773819',0,-11,4,-9,1,-6);dot('#d07229',4,-8,7,6);
      dot(C,6,-7,5,3);dot(B,5,-9,1.8);dot(B,8,-7,1.8);
      g.restore();
    }

    function drawPerson(p){
      if(p.state==='inside')return;
      if(p.job==='dog')puppy(p);
      const {x,y,gait,cold,skin,color,run,reach}=p;
      const k=S(p.depth),ice=w.ice>.72?p.skate:0,water=w.ice<.34?p.swim:0;
      const lay=S(p.lie),moving=p.walk*(1-ice)*(1-lay),step=Math.sin(gait);
      const stride=step*(moving+ice),pump=Math.abs(stride);
      const dir=p.face<0?-1:1;
      const turn=.84+.16*Math.abs(p.face);
      const inflate=(.69+.39*S((y-154)/34))*(1-.34*k)*(p.id===8 ? 0.91:1);
      const size=inflate*(1+.07*ice);
      const breathe=.38*Math.sin(t*3.2+p.id)*(1-moving)*(1-lay);
      const hip=-7-pump*(.67+run*1.6)-reach*(cold?1:4.7)+3*p.duck+breathe;
      const lean=.4+run*1.8+ice*1.4+reach*(cold?1.35:0);
      const shoulderX=M(lean,-6,lay),shoulderY=M(hip-4.5,-2,lay);
      const floatY=Math.sin(t*3+p.id);
      const sink=(8.4+floatY)*water;
      const ring=water*(1-run)*(p.id===3?0:1);
      g.save();
      if(k>0)clip(p.home-7,135,14*(1-S((p.depth-.28)/.72)),20);
      g.translate(x+1.5*k,y-3*k);
      g.scale(dir*size*turn,size);
      if(!water&&!lay)shadow(0,.75,14+ice*6);
      if(water>0){
        dot('#15617d7f',0,1,31*water,6*water);
        for(let j=0;j<3;j++)line('#dbffffc9',1.35,-14-j*6,j*2,-14-j*6+(8+floatY*2)*water,j*2);
      }
      g.save();
      if(water>0)clip(-36,-42,72,42+4*(1-water));
      g.translate(0,sink-p.hop*5.1);
      for(const j of [-1,1]){
        let foot=j*(1.46+stride*(3.55+run*1.45))-ice*2.4;
        let ankle=-1-Math.max(0,j*Math.cos(gait))*moving*(1.36+run*2.7)-reach*(cold?1:4.7);
        if(j<0){ankle-=p.hop*3;foot-=p.hop*3}
        const knee=M(foot*.5+.55+run*2+ice,7.4,lay);
        const ky=M(hip+2.6,j<0?-.7:-5-1.25*Math.sin(t*1.4+p.id),lay);
        foot=M(foot,j===1?14:16,lay);ankle=M(ankle,.65+j,lay);
        const pants=cold?B:skin;
        line(pants,2.55,j*1.2,M(hip,-1,lay),knee,ky);
        line(pants,2.44,knee,ky,foot,ankle);
        line(ice>.5?C:lay>.5?skin:B,2.18,foot-.45,ankle,foot+1.62,ankle-.8*lay);
        if(ice>.01)line('#254975',1.12,foot-1.5,ankle+1.43,foot-1.5+4.65*ice,ankle+1.43);
      }
      function arm(j) {
        const ax=shoulderX+2.75*j*(1-lay),ay=shoulderY;
        let bx=ax-3.9*j*stride,by=ay+4.1;
        bx=M(bx,lean+j*8,ice);by=M(by,ay-1+j*2.6*step-6*p.hop,ice);
        bx=M(bx,lean+6.5*j,reach);by=M(by,ay-6.6,reach);
        if(water>0){
          const a=t*5.4+(j>0?Math.PI:0);
          bx=M(bx,ring?j*7.3:Math.cos(a)*8,water);
          by=M(by,ring?-10:-9+Math.sin(a)*7,water);
        }
        bx=M(bx,lean+j*(7.5+1.64*step),run);
        by=M(by,ay-6+3.8*Math.sin(gait+j*.97),run);
        bx=M(bx,-1,lay);by=M(by,1,lay);
        const ex=(ax+bx)*.5+run*j*2,ey=(ay+by)*.5+run*1.8;
        line(color,2.92,ax,ay,ex,ey);line(cold?color:skin,2.2,ex,ey,bx,by);
        dot(cold?B:skin,bx,by,2.9);
      }
      // The parasol and towel travel with their owner as a compact bundle.
      if(p.job==='towel'&&!cold&&p.gear<.48&&run<1) {
        const c=p.id===5?R:'#1b66e2';
        const packed=(1-S(p.gear/.48))*(1-run);
        g.save();g.translate(-4.2,-9.8);g.rotate(-.47);g.scale(packed,packed);
        line('#a35831',1.35,0,-8,0,9);
        tri(c,0,-10,-3.6,2,3.6,2);
        line(C,1.2,0,-5,0,.8);line(C,4,-2,3.8,2,3.8);
        line(c,1.15,0,2,0,5.6);
        g.restore();
      }
      arm(1);
      line(B,6.6,M(0,2,lay),M(hip+.2,-.5,lay),M(0,4,lay),M(hip-1.3,-.8,lay));
      line(color,cold?8:7.1,0,M(hip-1.4,-.5,lay),shoulderX,shoulderY-.45);
      if(cold){
        const scarf=p.id%2?R:Y;
        line(scarf,2.7,lean-2,hip-6,-8,hip-5+1.7*Math.sin(gait));
        line(scarf,3,lean-3,hip-6,lean+3,hip-6);
      }else line(C,1.25,-2.6,M(hip-2.5,-2.8,lay),2.6-4*lay,M(hip-2.5,1.9,lay));
      head(p,M(lean,-11.4,lay),M(hip-10.6,-2,lay));
      arm(-1);
      g.restore();
      if(ring>.05){
        dot(R,0,-1,23*ring,7*ring);
        for(const j of [-1,1])rect(C,j*5*ring-2*ring,-1-2.75*ring,4*ring,5.5*ring);
      }
      if(water>0){
        line('#f0ffff',1.57,-8*water,2,8*water,2);
        line('#f0ffffca',1.5,10,1,10+water*(5+3*floatY),1);
        if(ring<.3)for(let i=0;i<5;i++){
          const f=(t*1.65+.21*i)%1;
          dot(W,8-f*(15+9*run),-water*f*(1-f)*(19+23*run),2.35-f);
        }
      }
      g.restore();
    }

    for(const p of this.people)if(p.gear>0)umbrella(p);
    for(const p of this.people.slice().sort((a,b)=>a.y-b.y))drawPerson(p);

    const ball=this.ball;
    if(ball){
      const {x,h,dir,age,duration}=ball;
      if(ball.cold){
        const delta=4*(1-2*age/duration);
        line('#4268b09d',3,x-dir*4,h,x-dir*16,h+delta);
        line(W,2,x-dir*4,h-1,x-dir*16,h-1+delta);
        dot('#28548e',x,h,9.65);dot(W,x,h-.63,7.85);
      }else{
        const k=1-S(((ball.drop||0)-.26)/.35);
        shadow(x,211,13*k);
        g.save();g.translate(x,h);g.rotate(t*3.2);g.scale(k,k);
        dot('#934831',0,0,15.6);
        for(let j=0;j<6;j++){
          g.fillStyle=j%2?C:j===0?'#116ada':j===2?R:Y;
          g.beginPath();g.moveTo(0,0);g.arc(0,0,7.2,j*Math.PI/3,(j+1)*Math.PI/3+.02);g.fill();
        }
        dot(W,0,0,3.2);g.restore();
      }
    }
    for(const q of this.powder){
      const d=q.life*6+.87;
      dot('#5893bd',q.x,q.y,d);dot(W,q.x,q.y-.65,d*.85);
    }
    g.restore();
  }
}
