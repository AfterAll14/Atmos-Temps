'use strict';

// The sky and shore both cover their strips with opaque paint. Blit the
// unchanged pixels directly, preserving the overlap (shore covers rows 150–159).
// Keep the dynamic village and its weather on the same timebase.
module.exports = function optimize(game, createCanvas) {
  const land = game.land, houses = game.houses, emergency = game.emergency;
  compileLights(houses, createCanvas);
  const underwater = land.underwater.bind(land);
  land.underwater = () => {};
  function strip(owner, key, y, height, fps, winterFps) {
    const canvas = createCanvas(480, height);
    const g = canvas.getContext('2d');
    g.translate(0, -y);
    g.lineJoin = g.lineCap = 'round';
    let previous = -Infinity;
    return {
      canvas,
      update(w, frozen) {
        const rate = frozen ? winterFps : fps;
        if (w.time - previous < 1 / rate) return false;
        g.clearRect(0, y, 480, height);
        owner[key](g, w);
        previous = w.time;
        return true;
      }
    };
  }
  const sky = strip(land, 'sky', 0, 160, 6, 3);
  const shore = strip(land, 'shore', 150, 330, 6, 1.5);
  const roofs = strip(houses, 'draw', 55, 105, 4, 2);
  const base = createCanvas(480, 480), bg = base.getContext('2d');
  bg.lineJoin = bg.lineCap = 'round';
  let usedSmoke, snow, heat, night;
  const stride = 480 * 4;
  // The native path consumes the same low-rate paints as textures. The live
  // objects between them are recorded as geometry in original painter order.
  // Changing backend keeps the simulation, strip clocks and control state.
  game.drawNative = g => {
    const w = game.w;
    const frozen = w.snow === 1 && w.night === 1 && w.ice === 1;
    const skyChanged = sky.update(w, frozen);
    const waterChanged = shore.update(w, frozen);
    const housesChanged = roofs.update(w, frozen);
    const smoke = emergency.roofs.some(r => r.puffs.length > 0);
    usedSmoke = undefined; // rebuild the CPU composite on a later fallback
    g.layer(0, sky.canvas, 0, skyChanged);
    g.layer(1, shore.canvas, 150, waterChanged);
    if (smoke) {
      underwater(g, w);
      emergency.drawSmoke(g, w);
    }
    g.layer(2, roofs.canvas, 55, housesChanged);
    land.street(g, w);
    if (!smoke) underwater(g, w);
    land.snowman(g, w);
    emergency.draw(g, w);
    game.residents.draw(g, w);
    land.flakesDraw(g, w);
  };
  game.draw = g => {
    const w = game.w;
    const frozen = w.snow === 1 && w.night === 1 && w.ice === 1;
    const skyChanged = sky.update(w, frozen);
    const waterChanged = shore.update(w, frozen);
    const housesChanged = roofs.update(w, frozen);
    const smoke = emergency.roofs.some(r => r.puffs.length > 0);
    const rebuild = skyChanged || waterChanged || housesChanged || smoke !== usedSmoke ||
      w.snow !== snow || w.heat !== heat || w.night !== night;
    if (rebuild) {
      const dst = base.data();
      sky.canvas.data().copy(dst, 0, 0, 150 * stride);
      shore.canvas.data().copy(dst, 150 * stride);
      if (!smoke) {
        bg.drawImage(roofs.canvas, 0, 55);
        land.street(bg, w);
      }
      usedSmoke = smoke;
      snow = w.snow; heat = w.heat; night = w.night;
    }
    g.save();
    g.lineJoin = g.lineCap = 'round';
    base.data().copy(g.canvas.data());
    underwater(g, w);
    if (smoke) {
      emergency.drawSmoke(g, w);
      g.drawImage(roofs.canvas, 0, 55);
      land.street(g, w);
    }
    land.snowman(g, w);
    emergency.draw(g, w);
    game.residents.draw(g, w);
    land.flakesDraw(g, w);
    g.restore();
  };
};

// A stable roof still has 98 independently flickering windows. Lighting only
// changes green/blue within each pane. Let Skia compute every possible output
// of those channels at the source 2x resolution, including all occlusion,
// antialiasing, timber, shadows and snow, then select exact samples per pane.
// There are three stable base palettes. All melts go through the full painter.
function compileLights(houses, createCanvas) {
  const source = houses.paint.toString();
  const needle = 'const glass=k===1?warm:';
  const glow = 'if(heat>.01)for(';
  if (!source.includes(needle) || !source.includes(glow)) return;
  const paint = houses.paint;
  const draw = Function('windowColor', 'return function ' +
    source.replace(needle, 'const glass=k===1?windowColor(seed,x):')
          .replace(glow, 'if(false)for('));
  const lamps = Function('g', 'heat', 'time', 'const rect=(c,x,y,w,h)=>{g.fillStyle=c;g.fillRect(x,y,w,h);};' +
    source.slice(source.indexOf(glow), source.lastIndexOf('g.restore();')));
  const cv = createCanvas(904, 200), c = cv.getContext('2d');
  function build(snow, heat) {
    const panes = [];
    let next = 0;
    const pass = draw((seed,x) => {
      if (!panes[next]) panes[next] = {seed, x, green: [], blue: []};
      return panes[next++].color || '#ffb853';
    });
    function render(color) {
      next = 0;
      for (let i=0; i<panes.length; i++) panes[i].color=color(i);
      c.setTransform(2,0,0,2,-28,-116);
      c.clearRect(14,58,452,100);
      pass.call(houses,c,0,snow,heat);
      return c.canvas.data();
    }
    const minColor = '#ffb853', maxColor = '#ffd06a';
    // The first pass discovers the pane order for this palette.
    render(() => minColor);
    const low = Buffer.from(render(() => minColor));
    const high = Buffer.from(render(() => maxColor));
    const positions = [], ids = [];
    for (let i=0; i<low.length; i++) if (low[i]!==high[i]) {
      positions.push(i); ids.push(0);
    }
    // Verify that each visible sample depends on exactly one window.
    for (let bit=1; bit<panes.length; bit*=2) {
      const image = render(id => (id & bit) ? maxColor : minColor);
      for (let j=0; j<positions.length; j++) {
        const i=positions[j];
        if (image[i]===high[i]) ids[j]|=bit;
        else if (image[i]!==low[i]) return null;
      }
    }
    for (let j=0; j<positions.length; j++) {
      const i = positions[j], p=panes[ids[j]];
      if (!p || (i%4!==1 && i%4!==2)) return null;
      (i%4===1?p.green:p.blue).push(i);
    }
    const channels=[];
    for (const p of panes) for (const name of ['green','blue']) {
      const index = Int32Array.from(p[name]);
      p[name] = { index, columns:new Uint8Array(index.length*25) };
      channels.push(p[name]);
    }
    for (let v=0;v<=24;v++) {
      const color = '#ff'+(184+v).toString(16)+(83+Math.min(v,23)).toString(16);
      const image = render(() => color);
      for(const {index, columns} of channels) {
        const offset = index.length*v;
        for(let j=0; j<index.length; j++) columns[offset+j]=image[index[j]];
      }
    }
    return {low, panes};
  }
  const snow = build(1,0), beach = build(0,0), fire = build(0,1);
  function write(dst, { index, columns }, value) {
    const offset = index.length * value;
    for(let j=0; j<index.length; j++) dst[index[j]]=columns[offset+j];
  }
  houses.paint = function(g, time, frost, heat) {
    const table = frost===1&&heat===0?snow:frost===0?(heat===0?beach:heat===1?fire:null):null;
    if (!table) return paint.call(this, g, time, frost, heat);
    const dst=g.canvas.data();
    table.low.copy(dst);
    for (const p of table.panes) {
      const t = .60 + .18*Math.sin(time*1.41 + p.seed*2.2 + p.x*.043);
      write(dst, p.green, Math.round(155*(1-t)+223*t)-184);
      write(dst, p.blue, Math.round(55*(1-t)+121*t)-83);
    }
    if (heat===1) { g.save(); lamps(g, heat, time); g.restore(); }
  };
}
