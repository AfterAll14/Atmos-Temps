// All actions belong to one continuously running village. Temperature inputs
// only change targets. Nothing in the scene is reloaded on a climate change.
class VillageGame {
  static holdSeconds=6;
  static tourSeconds=96;
  static tour(time){
    // Start with a short CPU spike. Only the longer rise should bring the thaw.
    // The GPU then leads the excursion into the hottest band.
    const path=[[0,37,29],[1,37,30],[2,49,31],[3,50,31],[4,39,30],[6,42,33],[8,48,36],
      [14,54,41],[21,59,48],[25,58,52],[29,67,67],[31,71,75],[37,81,78],
      [42,82,77],[45,81,76],[48,75,70],[50,65,56],[57,59,49],[61,57,46],
      [65,50,43],[67,42,37],[74,37,32],[81,36,31],[91,38,30],[96,37,29]];
    const t=time%VillageGame.tourSeconds;
    let i=1;
    while(i<path.length-1&&path[i][0]<t)i++;
    const a=path[i-1],b=path[i],p=(t-a[0])/(b[0]-a[0]);
    return [1,2].map(j=>Math.round(a[j]+p*(b[j]-a[j])));
  }
  constructor(){
    this.w={time:0,goal:'winter',target:'winter',pendingSeconds:0,cpu:37,gpu:29,
      heat:0,snow:1,night:1,ice:1,flurry:1,alarm:false};
    this.land=new Scenery();
    this.residents=new Residents();
    this.houses=new Houses();
    this.emergency=new Emergency();
    this.level={snow:1,ice:1,heat:0,night:1,flurry:1};
  }
  temperatures(cpu,gpu){
    const w=this.w, peak=Math.max(cpu,gpu);
    w.cpu=cpu;w.gpu=gpu;
    const target=peak>=75?'fire':peak>=45?'beach':'winter';
    if(w.target!==target){
      w.target=target;
      w.pendingSeconds=0;
    }
  }
  step(dt){
    const w=this.w,d=this.level;
    w.time+=dt;
    // Only a continuous stay in the same temperature band counts. Raw numbers
    // stay live, and changing which chip is hotter doesn't reset the hold.
    if(w.target!==w.goal){
      w.pendingSeconds+=dt;
      if(w.pendingSeconds+1e-9>=VillageGame.holdSeconds){
        w.goal=w.target;
        w.pendingSeconds=0;
      }
    }
    const frost=w.goal==='winter',fire=w.goal==='fire';
    // Give the air, ground and water different thermal inertia. On a reversal
    // each carries on from its actual position and all velocities stay bounded.
    const drive=(key,on,seconds)=>{
      const a=d[key]=Math.min(1,Math.max(0,d[key]+(on?1:-1)*dt/seconds));
      w[key]=a*a*(3-2*a);
    };
    drive('heat',fire&&d.snow<.53,fire?7.8:6.4);
    drive('night',frost,8.2);
    drive('flurry',frost&&d.heat<.24,3.5);
    drive('snow',frost&&d.heat<.32,11);
    if((frost&&d.snow>.31)||(!frost&&d.snow<.69))drive('ice',frost,6.8);
    this.emergency.step(dt,w);
    this.residents.step(dt,w);
    this.land.step(dt,w);
  }
  tap(x,y){
    if(!Number.isFinite(x+y)||Math.hypot(x-240,y-240)>240)return false;
    if(y<170&&this.emergency.splash(x,y))return true;
    if(y>=213){this.land.feed(Math.min(361,Math.max(119,x)));return true;}
    return false;
  }
  draw(g){
    const w=this.w,L=this.land;
    g.save();g.lineCap='round';g.lineJoin='round';
    L.sky(g,w);L.shore(g,w);
    this.emergency.drawSmoke(g,w);
    this.houses.draw(g,w);
    L.street(g,w);
    L.snowman(g,w);
    this.emergency.draw(g,w);
    this.residents.draw(g,w);
    L.flakesDraw(g,w);
    g.restore();
  }
  drawPanel(g,glass,digits){
    g.drawImage(glass,0,0,480,480);
    const w=this.w;
    [w.cpu,w.gpu].forEach((n,i)=>{
      const x=62+176*i;
      if(n<100){
        g.drawImage(digits,n%10*180,(10*i+Math.floor(n/10))*134,180,134,x,285,180,134);
      }else{
        // The sheet contains 00..99. Compose 100..130 from the units
        // glyphs, keeping each reading centered in its original half.
        [...String(n)].forEach((digit,j)=>
          g.drawImage(digits,Number(digit)*180+90,i*1340,90,134,x+6+j*56,285,56,134));
      }
    });
  }
}
