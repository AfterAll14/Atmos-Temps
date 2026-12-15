// Each instance owns its response, airborne water, and drifting smoke.
// Elapsed seconds drive motion. No event depends on the display frame rate.
class Emergency {
    constructor() {
        this.travel = 0;
        this.speed = 0;
        this.bursts = [];
        this.clicks = 0;
        this.clearTime = 0;
        this.roofs = [[140,112], [332,111], [262,116]].map(([x,y],i) => ({
            x, y, size:i===2 ? .72 : 1, strength:0, steam:0, wet:0, water:0,
            emission:0, serial:i*8, spray:[], puffs:[]
        }));
    }

    #unit(n) { return Math.max(0, Math.min(1, n)); }
    #sin(turns) { return Math.sin(turns*2*Math.PI); }
    #ease(x,a,b) {
        const p = this.#unit((x-a)/(b-a));
        return p*p*(3-2*p);
    }

    splash(x,y) {
        let roof, best=Infinity;
        for (const r of this.roofs) {
            const d=(r.x-x)**2+(r.y-y)**2;
            if (r.strength>.001 && d<best) { roof=r; best=d; }
        }
        if (!roof) return false;
        if (this.bursts.length>=12) {
            // A rapid succession of clicks must still put water on the fire.
            const oldest=this.bursts.shift();
            if (oldest.age<.30) oldest.roof.water=1;
        }
        this.bursts.push({roof,age:0,offset:13*this.#sin(++this.clicks*.618)});
        return true;
    }

    #pour(g,{roof,age,offset}) {
        // Individual droplets fall onto the roof, then rebound and disperse.
        for (let i=0;i<32;i++) {
            const a=age-(i%7)*.021;
            if (a<=0 || a>=.82) continue;
            const u=Math.max(0,1-a/.30), v=Math.max(0,(a-.30)/.52);
            const x=roof.x+offset*u+this.#sin(i*.382)*(12+20*v);
            const y=roof.y-4-62*u*(2-u)-v*(1-v)*(52+46*this.#sin(i*.614))+13*v*v;
            const size=(1-v)*this.#unit(a/.075);
            this.#spot(g,0x158fdc,x,y,2.9*size,(3+3*u)*size,195);
            this.#spot(g,i%2?0x8dfaff:0xffffff,x-.3,y-.4,1.85*size,(2+3*u)*size);
        }
    }

    step(dt,w) {
        for (const b of this.bursts) {
            if (b.age<.30 && b.age+dt>=.30) b.roof.water = 1;
            b.age += dt;
        }
        while (this.bursts.length && this.bursts[0].age>=.95) this.bursts.shift();
        const hot = w.goal === 'fire' && w.heat > .22;
        const engaged = this.travel > 0;
        if (hot || this.roofs.some(r=>r.strength>0)) this.clearTime = 0;
        else if (engaged) this.clearTime += dt;

        // The reversible route includes parking, unloading, then raising the ladder.
        // Hold the nozzles still while the last water is airborne.
        // A recall mid-route brakes the engines before they change direction.
        const desired = hot || (engaged && this.clearTime<=.94) ? 1 : engaged ? -1.32 : 0;
        this.speed += Math.max(-6*dt,Math.min(6*dt,desired-this.speed));
        this.travel = Math.max(0,Math.min(4.5,this.travel + dt*this.speed));
        if (this.travel===0 || this.travel===4.5) this.speed=0;
        w.alarm = hot || this.travel>0;

        for (const [k,r] of this.roofs.entries()) {
            // Retain the start and end of every pulse for a flight time. A second
            // callout while the pumps shut down shouldn't teleport a stream.
            const pump = this.travel >= 4.11 + .12*k && this.clearTime < .39;
            const spray = r.spray;
            let hitting = false;
            for (const pulse of spray) {
                pulse.head += dt/.456;
                if (!pump || pulse.tail>0) pulse.tail += dt/.456;
                if (pulse.head>=1 && pulse.tail<1) hitting = true;
            }
            while (spray.length && spray[0].tail >= 1) spray.shift();
            if (pump && (!spray.length || spray[spray.length-1].tail>0))
                spray.push({head:0,tail:0});
            r.wet = this.#unit(r.wet + dt*(hitting ? .54 : -.89));
            const level = this.#unit((w.heat-.22)/.54);
            const gust = .065*this.#sin(w.time*.24+k*.31)+.044*this.#sin(w.time*.63-k*.19);
            r.water = Math.max(0,r.water - dt*.44);
            const cooling = this.#ease(r.water,0,.72);
            const target = hot ? level*(1-(.43+gust)*r.wet)*(1-.92*cooling) : 0;
            const rate = target>r.strength ? .46 : r.water>.72 ? 2.6 : hot ? .32 : hitting ? .345 : .48;
            r.strength += Math.max(-rate*dt,Math.min(rate*dt,target-r.strength));
            const mist = hitting || cooling>.05 ? 1-this.#ease(r.strength,.03,.5) : 0;
            r.steam += Math.max(-dt*.74,Math.min(dt*1.9,mist-r.steam));
            this.#drift(r,dt);
        }
    }

    #drift(r,dt) {
        const clouds = r.puffs;
        for (const p of clouds) p.q += dt/4;
        while (clouds.length && clouds[0].q>=1) clouds.shift();
        if (r.strength<=0 && r.steam<=0) return;
        // A puff keeps its colour as it rises, leaving the older soot overhead.
        r.emission += dt*6;
        if (r.emission >= 1) {
            r.emission -= 1;
            const m = r.steam;
            clouds.push({q:0, i:r.serial++,
                alpha:Math.min(1,r.strength*5+m)*(54+84*r.strength),
                shade:(49+Math.floor(206*m))<<16 | (26+Math.floor(211*m))<<8 | 52+Math.floor(145*m)
            });
        }
    }

    drawSmoke(g,w) {
        const t = w.time/12;
        g.save();
        for (const [k,r] of this.roofs.entries()) {
            for (const {q,i,shade,alpha} of r.puffs) {
                const radius=(7+15*q)*r.size;
                const x=r.x+q*(29+10*this.#sin(i*.28+k+t))+8*this.#sin(2*t+i*.3);
                const y=r.y-10-q*109;
                const opacity=(1-q)*alpha*this.#ease(q,0,.05);
                this.#spot(g,shade,x,y,radius*1.22,radius,opacity);
                this.#spot(g,shade,x,y+3,radius,radius*.8,opacity/2);
            }
        }
        g.restore();
    }

    draw(g,w) {
        if (!w.alarm && !this.bursts.length) return;
        const t=w.time/12, p=this.travel;
        g.save();
        g.lineCap='round';
        g.lineJoin='round';
        for (const [k,r] of this.roofs.entries()) this.#blaze(g,t,k,r);
        const left=this.#ease(p,.17,2.71), right=this.#ease(p,.48,3.09);
        const a=-54+220*left, b=534-175*right;
        this.#engine(g,a,true,4*left*(1-left),t,w.snow);
        this.#engine(g,b,false,4*right*(1-right),t,w.snow);
        const ladder=this.#ladder(g,a-17,this.#ease(p,2.71,4.31));
        const l=this.#ease(p,2.71,4.11), r=this.#ease(p,3.09,4.23);
        if (l>.015) this.#jet(g,this.#crew(g,a,102,194,l,t,true),t,24,0);
        if (r>.015) this.#jet(g,this.#crew(g,b,301,192,r,t+.24,false),t,26,1);
        this.#jet(g,ladder,t,25,2);
        for (const b of this.bursts) this.#pour(g,b);
        g.restore();
    }

    #color(rgb,alpha) {
        return 'rgba('+(rgb>>16)+','+((rgb>>8)&255)+','+(rgb&255)+','+(alpha/255)+')';
    }
    #box(g,rgb,x,y,w,h,a=255) {
        g.fillStyle=this.#color(rgb,a);
        g.fillRect(x,y,w,h);
    }
    #spot(g,rgb,x,y,rx,ry,a=255) {
        if (a<=0) return;
        g.fillStyle=this.#color(rgb,a);
        g.beginPath(); g.ellipse(x,y,rx,ry,0,0,2*Math.PI); g.fill();
    }
    #line(g,rgb,width,x,y,xx,yy,a=255) {
        g.lineWidth=width; g.strokeStyle=this.#color(rgb,a);
        g.beginPath(); g.moveTo(x,y); g.lineTo(xx,yy); g.stroke();
    }
    #blur(g,x,y,rx,ry,rgb,alpha) {
        g.save(); g.translate(x,y); g.scale(rx,ry);
        const light=g.createRadialGradient(0,0,0,0,0,1);
        light.addColorStop(0,this.#color(rgb,alpha));
        light.addColorStop(1,this.#color(rgb,0));
        g.fillStyle=light; g.fillRect(-1,-1,2,2); g.restore();
    }

    #blaze(g,t,k,{x,y,size,strength}) {
        if (strength<.001) return;
        const s=size*(.19+.81*strength);
        g.save();
        g.globalAlpha*=this.#ease(strength,0,.12);
        this.#blur(g,x,y-13,53*s,57*s,0xff4906,240);
        for (let i=0;i<9;i++) {
            const p=(i%2===0?1:-1)*Math.floor((9-i)/2)*5.4;
            const u=t*16+i*.42+k*.35;
            let h=(46-Math.abs(p)*.94+7*this.#sin(u)+4*this.#sin(u*1.5))*s;
            let a=x+p*s, b=y+5-Math.abs(p)*.17, w=9*s;
            for (let j=0;j<3;j++) {
                const lean=(8*this.#sin(u*.75)+6)*s*(1-.2*j);
                g.beginPath();
                g.moveTo(a-w,b-5*s);
                g.bezierCurveTo(a-w*1.55,b-h*.50,a+lean*1.1,b-h*.63,a+lean*.85,b-h);
                g.bezierCurveTo(a+lean+w*.75,b-h*.67,a+w*1.5,b-h*.40,a+w,b-5*s);
                g.bezierCurveTo(a+w*.7,b+4*s,a-w*.55,b+5*s,a-w,b-5*s);
                g.fillStyle=this.#color(j===0?0xff3515:j===1?0xff9c05:0xfff772,238);
                g.fill();
                h*=.72; w*=.80;
            }
        }
        this.#blur(g,x,y,31*s,10*s,0xfffcc5,246);
        for (let i=0;i<27;i++) {
            const q=(9*t+i*.267+k*.143)%1;
            const sx=x+s*(25*this.#sin(i*.19)+19*q+6*this.#sin(i*.7+q)),sy=y-9-70*q*s;
            this.#line(g,i%2===0?0xffc84c:0xfff4c9,1.6,sx,sy,sx+1,sy-3*s,(1-q)*251);
        }
        g.restore();
    }

    #jet(g,[sx,sy],t,arch,id) {
        const r=this.roofs[id];
        if (!r.spray.length) return;
        const x=r.x+this.#sin(4*t+.29*id)*9+this.#sin(7*t)*2;
        const y=r.y+this.#sin(5*t+.36*id)*4;
        const px=u=>sx+(x-sx)*u;
        const py=u=>sy+(y-sy)*u-4*arch*u*(1-u);
        for (const pulse of r.spray) {
            const head=Math.min(1,pulse.head), tail=pulse.tail;
            g.beginPath(); g.moveTo(px(tail),py(tail));
            for (let j=1;j<=20;j++) {
                const u=tail+(head-tail)*j/20;
                g.lineTo(px(u),py(u));
            }
            g.lineWidth=4.2;g.strokeStyle=this.#color(0x269ddf,169);g.stroke();
            g.lineWidth=1.8;g.strokeStyle='#ecffff';g.stroke();
            for (let i=0;i<22;i++) {
                const u=(t*21+i*.618+id*.12)%1;
                if (u<head && u>tail)
                    this.#spot(g,i%2===0?0xffffff:0x88deff,px(u)+u*this.#sin(i*.423)*5,
                        py(u)+u*u*this.#sin(i*.193)*6,1.1,1.4);
                const age=(t*25+i*.337)%1;
                if (age<=(pulse.head-1)*2.85)
                    this.#spot(g,i%2===0?0x99e8ff:0xffffff,x+age*this.#sin(i*.618)*19,
                        y-age*(1-age)*(38+27*this.#sin(i*.145))+10*age*age,1+1.6*(1-age),1.6,225*(1-age));
            }
        }
    }

    #beacon(g,x,y,color,power)
    {
        this.#box(g,0x182332,x-5,y,10,2);
        this.#box(g,color,x-4,y-3,8,3);
        let strength=Math.floor(220*power*power);
        for(let i=1;i<=4;++i) this.#spot(g,color,x,y-1,4*i,2.8*i,strength/(3*i));
        this.#spot(g,0xffffff,x,y-1,3.7,1.8,strength);
        this.#line(g,0xfff7e1,1,x-9,y-1,x+9,y-1,strength/2);
        this.#spot(g,color,x,1,15,3,strength/3);
    }
    #wheel(g,x,travel)
    {
        this.#spot(g,0x340f17,x,-7,8.9,8.8);
        this.#spot(g,0x101927,x,-7,7.2,7.2);
        this.#spot(g,0xb2c7cc,x,-7,4.25,4.25);
        this.#spot(g,0x435063,x,-7,2.6,2.6);
        for(let i=0;i<3;i++)
        {
            let a=travel/45+i/3.0;
            this.#spot(g,0xfff7e1,x+this.#sin(a)*3,-7+this.#sin(a+.25)*3,.78,.78);
        }
    }
    #engine(g,x,left,drive,t,snow)
    {
        g.save();
        g.translate(x,177);
        let s=left?1:.86;
        g.scale(left?s:-s,s);
        this.#spot(g,0x131325,0,-.5,44,4.8,109);
        for(let i=0;i<8;i++)
        {
            let age=((t*9+i*.125)%1);
            this.#spot(g,snow>.3?0xfff7e1:0xe2c8a8,-29-31*age,-3-7*age,3+7*age,2+4*age,Math.floor(110*drive*(1-age)));
        }
        this.#box(g,0x182332,-39,-12,79,7);
        this.#box(g,0x9a1924,-40,-26,52,17);
        this.#box(g,0xed2827,-39,-25,50,14);
        this.#box(g,0x182332,-40,-27,52,2);
        this.#box(g,0xfff7e1,-39,-25,49,1.4);
        // Roll-up equipment locker, valve panel and hose coupling.
        this.#box(g,0x182332,-36,-22,21,11);
        for(let j=0;j<4;j++)this.#box(g,0xb2c7cc,-35,-21+j*2.4,19,1.7);
        this.#box(g,0x182332,-12,-22,18,10);
        this.#spot(g,0xb2c7cc,-7,-17,4,4); this.#spot(g,0x3d5763,-7,-17,2.6,2.6);
        for(let i=0;i<2;i++){this.#spot(g,0xffbc22,1,-19+i*4,1.4,1.4);this.#box(g,0xb2c7cc,3,-20+i*4,2,2);}
        this.#box(g,0xffbc22,-40,-12,52,2.1);
        for(let i=0;i<3;i++)this.#line(g,0xfff7e1,1.8,-39,-22+4*i,-37,-20+4*i);
        this.#box(g,0xed2827,12,-28,23,19);
        this.#box(g,0xfff7e1,12,-28,23,3);
        this.#box(g,0x182332,14,-25,21,10);
        this.#box(g,0x5594ae,15,-24,7,8);this.#box(g,0x306282,24,-24,9,8);
        this.#line(g,0xa7edf5,1.7,16,-18,20,-23);
        this.#spot(g,0x182332,28,-19,3,3);this.#spot(g,0xffbc22,28,-21,3,1.8);
        this.#line(g,0x182332,2.7,34,-24,38,-14);
        this.#box(g,0xed2827,31,-15,9,7);
        this.#box(g,0xfff7e1,12,-15,26,2.5);
        this.#box(g,0xb2c7cc,33,-9,9,3);this.#box(g,0xffe47b,37,-14,3.5,4);
        this.#box(g,0xfff7e1,-41,-9,8,3);this.#box(g,0xff8044,-41,-15,3,4);
        this.#line(g,0xb2c7cc,2,-12,-6,13,-6);
        this.#wheel(g,-24,x/s*(left?1:-1));this.#wheel(g,26,x/s*(left?1:-1));
        let flash=t*19+(left?0:.37);
        this.#beacon(g,24,-30,0x348cff,this.#unit(.5+this.#sin(flash)));
        this.#beacon(g,-35,-29,0xff2012,this.#unit(.5-this.#sin(flash)));
        if(!left)
        {
            for(let i=-25;i<9;i+=6)this.#box(g,0xb2c7cc,i,-31,1.6,4);
            this.#line(g,0xfff7e1,1.9,-26,-31,9,-31);
        }
        g.restore();
    }

    #ladder(g,x,lift)
    {
        g.save();
        let tilt=-30*lift, length=39+36*lift;
        g.translate(x,148);
        g.rotate(tilt*Math.PI/180);
        this.#line(g,0x182332,7,0,0,length,0);
        for(let j=2;j<length-1;j+=6)this.#line(g,0xb2c7cc,1.6,j,-3,j+3,3);
        for(let side=-1;side<=1;side+=2)
        {
            this.#line(g,0xfff7e1,1.7,0,side*3,length,side*3);
            this.#line(g,0xed2827,2.3,0,side*3,35,side*3);
        }
        this.#spot(g,0x182332,0,0,5,5); this.#spot(g,0xb2c7cc,0,0,3,3);
        this.#box(g,0xed2827,length-4,-5,8,9);
        this.#line(g,0x182332,3,length,-3,length+7,-4);
        g.restore();
        let c=this.#sin(tilt/360+.25),d=this.#sin(tilt/360);
        return [x+c*(length+7)+4*d,148+d*(length+7)-4*c];
    }

    #firefighter(g,x,y,step,action,leader)
    {
        this.#spot(g,0x182332,x,y,7,1.6,95);
        let bob=Math.abs(step);
        for(let i=-1;i<=1;i+=2)
        {
            let foot=x+i*(3+step*3);
            this.#line(g,0x182332,3.5,x,y-7+bob,foot,y-1);
            this.#line(g,0x182332,2.6,foot,y-1,foot+1.5,y-1);
            this.#line(g,0xffbc22,1.6,foot-1,y-4,foot+1,y-4);
        }
        x+=action*1.4;y+=bob;
        this.#line(g,0x182332,7,x,y-12,x-1,y-8);
        this.#line(g,0xffbc22,2,x-4,y-8,x+2,y-8);
        this.#line(g,0xb2c7cc,3,x-4,y-14,x-5,y-9);
        this.#spot(g,0x182332,x+1,y-16,4,4);
        this.#box(g,0xa5e0f5,x+2,y-17,3,2.5);
        let helmet=leader?0xffc834:0xff6431;
        this.#spot(g,helmet,x+1,y-19,4.4,3.2);
        this.#line(g,helmet,1.8,x-4,y-18,x+6,y-18);
        this.#box(g,0xfff7e1,x+1,y-21,1.6,3);
        this.#line(g,0x182332,3.7,x,y-12,x+6,y-10-3*action);
        this.#spot(g,0xffbc22,x+4,y-11-2*action,1.4,1.6);
    }

    #crew(g,truck,target,y,deploy,t,left)
    {
        let x=truck-4+(target-truck+4)*deploy;
        y=175+(y-175)*deploy;
        let socket=truck+(left?-7:6);
        let step=this.#sin(31*t)*(1-deploy);
        let action=this.#unit((deploy-.6)*2.5);
        let tipX=x+9+action*3,tipY=y-10-7*action;
        let tip=[tipX,tipY];
        for(let i=0;i<2;i++) {
            g.beginPath();
            g.moveTo(socket,left?160:162);
            g.bezierCurveTo(socket+5,175+33*deploy,x-48*deploy,y-7,x-6,y-9);
            g.bezierCurveTo(x,y-13,x+5,y-7,tipX,tipY);
            g.lineWidth=i?2.5:4.5;
            g.strokeStyle=i?'#ffbd35':'#562c1d';
            g.stroke();
        }
        this.#firefighter(g,x-14*deploy,y-3,-step,action,false);
        this.#firefighter(g,x,y,step,action,true);
        this.#line(g,0x182332,3.4,x+7,y-11-action,tipX,tipY);
        this.#spot(g,0xb2c7cc,tipX,tipY,1.7,1.7);
        return tip;
    }
}
