// The village centre lives on a small transparent strip. Positions are in the
// same 480-unit space as the lake and the villagers, including the doorways.
class Houses {
    constructor() {
        this.layer = null;
        this.roofs = new Map();
        this.runoff = [];
        this.previous = null;
        this.noise = new Float32Array(1024);
        let n = 12781;
        for (let i=0; i<this.noise.length; ++i) {
            n = (Math.imul(n,1664525) + 1013904223) >>> 0;
            this.noise[i] = n / 4294967296;
        }
    }

    draw(g,w) {
        const snow = Math.min(1,Math.max(0,w.snow || 0));
        const heat = Math.min(1,Math.max(0,w.heat || 0));
        const now = w.time || 0;
        // No DOM dependency. Caching stays optional for non-browser renderers.
        if (this.layer === null) {
            this.layer = typeof OffscreenCanvas === 'function'
                ? new OffscreenCanvas(904,200) : false;
        }
        // The largest drift moves under a pixel between 12 Hz repaints over
        // the 11 s thaw. Keep the free-falling water on the full frame clock.
        const step = Math.floor(now*12);
        if (this.layer) {
            const prev = this.previous;
            if (!prev || step !== prev.step || Math.abs(prev.snow-snow)>=.025 ||
                Math.abs(prev.heat-heat)>=.025 || (!snow && prev.snow) || (snow===1 && prev.snow!==1)) {
                const c=this.layer.getContext('2d');
                c.setTransform(2,0,0,2,-28,-116);
                c.clearRect(14,58,452,100);
                this.paint(c,step/12,snow,heat);
                this.previous={step,snow,heat};
            }
            g.drawImage(this.layer,14,58,452,100);
        } else {
            this.paint(g,step/12,snow,heat);
        }
        if (w.goal !== 'winter' && snow>0 && snow<1)
            this.drops(g,now,snow);
    }

    // Each roof has a fixed pattern of deeper drifts, thin spots and icicles.
    // Reuse it in both directions so a sudden weather reversal stays continuous.
    profile(x,width,rise,seed) {
        if (this.roofs.has(x)) return this.roofs.get(x);
        let k = Math.floor(x*13)+seed;
        const random = () => this.noise[k++ & 1023];
        const n = Math.ceil(width/3);
        const data = {surface:[], islands:[], lip:[], tiles:[]};
        const phase = random()*6.28;
        for(let i=0;i<=n;++i) {
            const u=width*i/n;
            const exposure=.25*Math.sin(phase+u*.31)+.12*Math.sin(phase*2+u*.78);
            data.surface.push({u, exposure, depth:random()*.21, start:random()*.12});
        }
        for(let u=2;u<width;u+=3+random()*3.4)
            data.lip.push({u,delay:.08+.62*random(),length:1.6+4.3*random(),phase:random()});
        for(let i=0;i<width*.25;++i)
            data.islands.push({u:random()*width,y:rise*(.23+.72*random()),r:1.6+random()*2.3,at:.04+.51*random()});
        for(let i=1;i<width;i+=3.6) data.tiles.push(random()*.6);
        this.roofs.set(x,data);
        return data;
    }

    drops(g,time,snow) {
        // A bead grows, falls with constant acceleration and splashes at the sill.
        const size=Math.min(1,snow*8,(1-snow)*8);
        g.save();
        for(const {x,y,phase} of this.runoff) {
            const u=(time*(.81+.39*phase)+phase*15)%1;
            if (u<.34) continue;
            const f=Math.max(0,(u-.68)/.26);
            const r=size*Math.min(1,(u-.34)*3.4);
            const pos=y+(153-y)*f*f;
            if(u<.94) {
                g.beginPath();
                g.ellipse(x,pos,r*1.06,r*(1.18+f),0,0,Math.PI*2);
                g.fillStyle='#75c7e8'; g.fill();
                g.fillStyle='#f4ffff'; g.fillRect(x-r*.47,pos-r*.9,r*.86,r);
            } else {
                const q=(u-.94)/.06;
                g.fillStyle='#bdedff';
                for(const d of [-1,1])
                    g.fillRect(x+d*3*q,153-6*q*(1-q),r*(1-q),r);
            }
        }
        g.restore();
    }

    paint(g, time, snow, heat) {
        g.save();
        g.lineJoin='round';
        g.lineCap='butt';
        this.runoff.length=0;
        const ink='#291e31', timber='#5c3240', gold='#ffcf72', cream='#ffedbf';
        const tau=2*Math.PI;
        const clamp=n=>Math.max(0,Math.min(1,n));
        const ease=n=>{ const k=clamp(n);return k*k*(3-2*k); };
        const mix=(a,b,k)=>{
            const u=parseInt(a.slice(1),16),v=parseInt(b.slice(1),16);
            const part=bit=>Math.round(((u>>bit)&255)*(1-k)+((v>>bit)&255)*k);
            return '#'+((1<<24)+(part(16)<<16)+(part(8)<<8)+part(0)).toString(16).slice(1);
        };
        const rect=(c,x,y,w,h)=>{g.fillStyle=c;g.fillRect(x,y,w,h);};
        const dot=(c,x,y,r)=>{
            if(r<=0)return;
            g.beginPath();g.arc(x,y,r,0,tau);g.fillStyle=c;g.fill();
        };
        const path=pts=>{
            g.beginPath();g.moveTo(pts[0],pts[1]);
            for(let i=2;i<pts.length;i+=2)g.lineTo(pts[i],pts[i+1]);
        };
        const stroke=(c,w,...pts)=>{
            path(pts);g.strokeStyle=c;g.lineWidth=w;g.stroke();
        };
        const shape=(c,...pts)=>{
            path(pts);g.closePath();g.fillStyle=c;g.fill();
        };
        const tint=(top,bottom,a,b)=>{
            const c=g.createLinearGradient(0,top-1,0,bottom+1);
            c.addColorStop(0,a);c.addColorStop(1,b);
            return c;
        };
        const arch=(c,x,y,w,h)=>{
            g.beginPath();
            g.arc(x,y+w/2,w/2,Math.PI,tau);
            g.lineTo(x+w/2,y+h);g.lineTo(x-w/2,y+h);
            g.closePath();g.fillStyle=c;g.fill();
        };
        const pane=(x,y,w,h,seed,shutters=false,arched=false)=>{
            const k=seed%6!==0 ? 1 : ease((snow-.17)/.25);
            const f=Math.sin(time*1.41+seed*2.2+x*.043);
            const warm=mix('#ff9b37','#ffdf79',.60+.18*f);
            const glass=k===1?warm:mix('#375372',warm,k);
            if(shutters)for(const side of [-1,1]){
                const sx=x+side*(w*.5+1.8)-.95;
                rect('#324253',sx,y,1.9,h);
                rect('#45848b',sx+.2,y,.8,h-1);
            }
            if(arched) {
                arch(ink,x,y-1,w+2,h+2);
                arch(glass,x,y,w,h);
            } else {
                rect(ink,x-w/2-1,y-1,w+2,h+2);
                rect(glass,x-w/2,y,w,h);
            }
            if(k>0) {
                rect(k===1?'#ffffc9':mix('#375372','#ffffc9',k),x-w*.39,y+h*.53,w*.32,h*.42);
                dot('#ffac331e',x,y+h*.5,w*1.12*k);
            }
            if(w>=4){
                rect(timber,x-.36,y+.1,.72,h);
                rect(timber,x-w/2,y+h*.4,w,.76);
            }
            rect('#291e31c2',x-w/2-1.6,y+h+.84,w+3.2,1.1);
            const cap=ease((snow-.15-.2*Math.sin(x))/.58);
            if(cap>.01)rect('#f9ffff',x-(w+3.2)*cap/2,y+h+1-cap*.85,(w+3.2)*cap,1.3*cap);
        };
        const door=x=>{
            arch('#352336',x,141.2,8.3,12.8);
            arch('#b35a37',x,142.4,5.7,11.6);
            arch('#ffcf65',x,143.2,4.4,3.2);
            dot(cream,x+1.4,150,.62);
        };
        const chimney=(x,y)=>{
            rect('#5e3646',x,y,5.2,12);
            rect('#d79673',x,y,3.2,10);
            rect('#a7584b',x,y+3,3.5,.84);
            rect(ink,x-1,y-1,7.2,2);
            rect('#ef9d65',x-1,y-1.5,7.2,.9);
            if(snow>0)rect('white',x+2.6-3.9*snow,y-1.3-1.6*snow,7.8*snow,2*snow);
        };
        const roof=(x,end,top,eave,slope,rgb,seed)=>{
            const width=end-x, rise=eave-top;
            const data=this.profile(x,width,rise,seed);
            const base=heat?mix(rgb,'#ff4226',heat*.18):rgb;
            shape(tint(top,eave,mix(base,'#ffc29e',.27),mix(base,ink,.34)),
                x,top,end,top+.8,end+slope,eave+.8,x+slope,eave);
            for(let i=0;i<data.tiles.length;i++){
                const p=data.tiles[i],u=1+i*3.6;
                stroke('#ffd6ca2f',.65,x+u+slope*p,top+rise*p,x+u+slope,eave);
            }
            for(let i=4;i<rise;i+=3.4){
                const dx=slope*i/rise;
                stroke('#291e313d',.85,x+dx,top+i,end+dx,top+i+.8);
            }
            stroke(ink,2.6,x+slope,eave,end+slope,eave+.8);
            stroke('#ffd1a6',.98,x,top,end,top+.8);
            stroke(ink,1.4,end,top+.8,end+slope,eave+.8);
            if(snow<.001)return;
            // Build opaque snow in local roof coordinates. The downslope front
            // retreats unevenly, exposing tiles between isolated drifts.
            g.save();
            g.transform(1,.8/width,slope/rise,1,x,top);
            g.beginPath();g.rect(0,-2,width,rise+2.6);g.clip();
            const cold=tint(-2,rise,'#ffffff','#c3ddf8');
            const field=data.surface;
            let old=0, last=0;
            g.beginPath();
            g.moveTo(0,-snow*1.55);
            for(let i=0;i<field.length;i++){
                const {u,exposure,depth,start}=field[i];
                const amount=ease((snow-start+exposure*Math.sin(Math.PI*snow))/(1-start-depth));
                const y=rise*amount;
                if(!i)g.lineTo(0,y);
                else g.quadraticCurveTo(last,old+snow*.8,(u+last)/2,(old+y)/2);
                old=y; last=u;
            }
            g.quadraticCurveTo(width,old+snow*.8,width,old);
            g.lineTo(width,-snow*1.55);g.closePath();
            g.fillStyle=cold;g.fill();
            for(const {u,y,r,at} of data.islands){
                const q=ease((snow-at)/.32);
                if(q<.015)continue;
                g.beginPath();g.ellipse(u,y,r*q,.66*r*q,0,0,tau);
                g.fillStyle=cold;g.fill();
            }
            g.restore();
            stroke('#f7ffff',1.7*snow,x,top-snow,end,top+.8-snow);
            // Residual caps hang over the warm eaves, then form icicles.
            for(const {u,delay,length,phase} of data.lip){
                const r=ease((snow-delay)/.31);
                if(r<=.02)continue;
                const x1=x+slope+u,y1=eave+u/width*.8;
                g.beginPath();g.ellipse(x1,y1,r*3.7,r*1.72,0,0,tau);
                g.fillStyle='#eaf8ff';g.fill();
                const tip=length*r*r;
                shape('#c5eaff',x1-1.2*r,y1,x1+1.2*r,y1,x1,y1+tip);
                if(r>.4)stroke('#ffffff',.65,x1-.35,y1,x1,y1+tip*.8);
                if(phase>.48 && x1>68 && x1<420 && (x!==226 || x1>249))
                    this.runoff.push({x:x1,y:y1+tip,phase});
            }
        };
        const balcony=(x,y,w)=>{
            rect('#291e316e',x+1,y+1,w,3.1);
            rect('#492737',x-1,y-1,w+2,2.3);
            for(let i=1;i<w;i+=3)rect('#573238',x+i,y-5.2,1.6,4.8);
            rect(timber,x-1,y-5.8,w+2,1.5);
            for(let i=2;i<w-1;i+=3.6){
                const phase=this.noise[Math.floor(x*3+i*8)&1023];
                const bud=ease((.89-.36*phase-snow)/.36);
                const petals=ease((.65-.41*phase-snow)/.22);
                const cap=ease((snow-.17-.53*phase)/.28);
                if(bud>0)dot('#235553',x+i,y-5.3-bud*.4,2.3*bud);
                if(petals>0){
                    dot(phase<.25?'#ff8458':'#ff5264',x+i+.55,y-5.4-1.1*petals,1.46*petals);
                    dot('#ffd192',x+i+.75,y-5.7-1.1*petals,.51*petals);
                }
                if(cap>0)dot('#faffff',x+i,y-5.84,cap*2.32);
            }
        };
        // Drips on the houses farther up the slope disappear behind each
        // nearer wall, just like the corresponding overhanging roofs.
        const occlude=(left,right)=>{
            for(let i=this.runoff.length-1;i>=0;--i)
                if(this.runoff[i].x>=left && this.runoff[i].x<=right)
                    this.runoff.splice(i,1);
        };
        const chalet=(left,width,top,rise,plaster,tiles,seed,beams,entry)=>{
            const side=width*.31, face=width-side, mid=left+face/2, y=top+rise;
            const edge=left+face, right=left+width;
            occlude(left,right);
            const wall=heat?mix(plaster,'#ff9a68',heat*.21):plaster;
            rect(mix(wall,'#33274e',.51),edge,y-1,side,155-y);
            shape(tint(top,154,mix(wall,'#ffedc3',.32),wall),
                left,y,mid,top,edge,y,edge,154,left,154);
            rect('#291e3164',edge,y,side,3);
            rect('#291e3178',left,152,width,2);
            rect('#5c3240b1',left,y,1.5,154-y);
            rect('#5c3240bf',edge-1,y,1.7,154-y);
            rect('#291e3170',right-1.5,y,1.5,154-y);
            if(beams){
                rect(timber,left,y-1,face,2.2);
                rect(timber,mid-1,top+2,2,rise-2);
                stroke(timber,1.8,left+2,y,mid,y-8,edge-2,y);
                rect(timber,left,138,face,2);
            }
            const h=Math.max(5,Math.min(8.3,133-y));
            for(const d of [-1,1])pane(mid+d*face*.25,y+3.2,4.5,h,seed+d,!beams);
            if(seed%3!==0)balcony(left+.7,137.2,face-1.4);
            pane(mid,top+rise*.50,4,4.2,seed+6,false,true);
            pane(edge+side/2,y+4,3.8,h,seed+2);
            pane(edge+side/2,143,3.8,6.6,seed+4);
            pane(mid+face*.246,143,5.1,6.8,seed+1);
            door(entry??mid-face*.19);
            if(seed%2===1)chimney(mid+side*.78,top-4);
            roof(mid,mid+side,top,y,face*.5+2.6,tiles,seed);
            stroke(ink,4.8,left-2.5,y+1,mid,top,edge+2.5,y+1);
            stroke(mix('#ffb888','#ffffff',snow),1.68+1.65*snow,
                left-3,y-.5,mid,top-1,edge+3,y-.5);
        };
        const inn=(x,w,y,walls,tiles,seed,entry)=>{
            const eave=y+15, right=x+w;
            occlude(x,right);
            shape(tint(eave,154,walls,mix(walls,timber,.26)),
                x,eave-1,right,eave-1,right,154,x,154);
            rect('#291e315a',x,eave,w,3.8);
            rect('#5c3240b4',x,139,w,1.4);
            rect(timber,x,eave,1.6,154-eave);
            rect(timber,right-2,eave,2,154-eave);
            for(let i=0;i<3;i++){
                const cx=x+w*(.17+.33*i);
                pane(cx,eave+5,5.2,7.9,seed+i,true);
                if(i===1 && entry!=null)door(entry);
                else pane(cx,142.2,6.6,10.7,seed+i+4,false,true);
            }
            chimney(right-15,y-7);
            roof(x-2,right-4,y,eave,5,tiles,seed);
            const a=x+w*.39;
            shape(walls,a-6,y+11,a-6,y+3,a,y-3,a+6,y+3,a+6,y+11);
            stroke(ink,3,a-8,y+4,a,y-3,a+8,y+4);
            stroke(mix('#ffc38b','#ffffff',snow),1.45+snow,a-8.3,y+3,a,y-4,a+8.3,y+3);
            pane(a,y+3,4.7,5.1,seed+3,false,true);
            if(seed%2===0)balcony(x+2,138,w-4);
        };
        const chapel=()=>{
            const x=231, stone='#ffdeb0';
            occlude(208,284);
            rect('#ba7864',208,123,76,31);
            rect(stone,235,123,48,31);
            for(let i=0;i<3;i++){
                const sx=247+12.6*i;
                pane(sx,132,5.8,14.2,9+i,false,true);
                rect('#b88367',sx+5.3,125,2.7,29);
                rect(cream,sx+5.3,126,1.05,28);
            }
            roof(226,270,105,125,15,'#2c677b',14);
            rect('#73443a',244,126,40,1.5);
            rect('#b78072',x-14,91,31,63);
            rect(stone,x-13,91,23,63);
            rect(cream,x-13,94,2.25,60);
            rect('#d69964',x+8,95,2,59);
            rect('#b77255',x-14,112,31,2);
            rect(cream,x-14,112,29,.8);
            rect('#bd7848',x-14,130,31,2);
            rect(cream,x-14,130,29,.9);
            for(let i=0;i<2;i++)pane(x-6.7+i*9.4,97.3,4.7,10.4,5+i*2,false,true);
            rect(ink,x+12,99,3.1,9);
            rect(gold,x+12.8,101,1.1,6);
            dot('#9d4a2b',x-2,122,7.4);
            dot('#303045',x-2,122,6.3);
            for(let i=0;i<12;i++){
                const a=i*Math.PI/6;
                dot(gold,x-2+5.1*Math.cos(a),122+5.1*Math.sin(a),i%3===0 ? .77 : .45);
            }
            stroke(cream,1.36,x-5.4,120,x-2,122,x+.6,118.5);
            dot(gold,x-2,122,1);
            arch('#ba6a47',x-2,134,14,20);
            arch(ink,x-2,135.8,11.7,18.2);
            arch('#e28345',x-2,137,9,17);
            arch('#ffdb78',x-2,137.8,8,4.6);
            rect(timber,x-2.6,142,1.1,12);
            rect('#2f2538',x-16,91.6,35,3.2);
            rect(gold,x-15,92,31,1);
            shape('#20344c',x,66,x+11,84,x+19,91.8,x-17,91.8,x-10,84);
            shape('#458884',x,68,x-2,90,x-15,90,x-10,84);
            shape('#29536a',x,68,x+9,90,x-2,90);
            stroke('#172d43',1.25,x,67,x-2,91);
            stroke(mix('#ffdc8b','#ffffff',snow),1.1+1.4*snow,x-17,91,x-10,84,x,67);
            if(snow>.01){
                const s=ease(snow);
                shape('#f4ffff',x-.5,69,x-2,90,x-2-15*s,90,x-2-8*s,84);
                stroke('#e8f6ff',2*s,x+11,84,x+19,92);
            }
            stroke('#683941',1.7,x,61,x,69);
            stroke(gold,1.4,x-3,63,x+3,63);
            dot(gold,x,67,1.9);
            dot('#ffffd3',x-.4,66.4,.82);
        };

        // Distant rooftops, then the front street in overlap order.
        rect('#5b3a47',31,126,420,28);
        inn(49,53,107,'#c78055','#453749',1);
        chalet(149,51,99,20,'#e6ac7e','#934b47',2,false);
        inn(196,42,103,'#de9d64','#925151',5);
        chalet(272,42,96,18,'#d68967','#963f3c',2,false);
        inn(371,57,100,'#ecac68','#905046',7);

        chalet(22,55,108,17,'#f2bd74','#36505f',8,true,34);
        inn(65,53,102,'#7bb0ae','#a73f39',2,91);
        chalet(108,60,95,23,'#ffdb94','#86302b',5,true,121);
        inn(160,49,108,'#f09c7d','#385578',7,185);
        chalet(190,31,113,14,'#e8b775','#853947',2,false,197);
        chapel();
        inn(282,41,109,'#e09780','#385175',1,302);
        chalet(306,57,96,23,'#f8c87a','#9b3d37',7,false,318);
        chalet(352,49,106,18,'#ffdfae','#3b5b66',6,true,363);
        inn(393,53,105,'#91af98','#a4523a',4,420);
        chalet(421,39,113,14,'#e59e72','#443f61',2,true,429);
        // The rightmost chalet slightly overhangs the neighbouring inn.
        door(420);

        if(heat>.01)for(const [x,y] of [[140,112],[262,116],[332,111]]){
            const glow=g.createRadialGradient(x,y,0,x,y,30);
            const intensity=(.5+.08*Math.sin(time*8.7+x*.4))*heat;
            glow.addColorStop(0,'rgba(255,104,38,'+intensity+')');
            glow.addColorStop(1,'rgba(255,64,0,0)');
            rect(glow,x-30,y,60,154-y);
        }
        g.restore();
    }
}
