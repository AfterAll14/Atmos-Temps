'use strict';

// One request produces one JPEG. This child has no hardware or sensor access.
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const { once } = require('node:events');
process.env.DISABLE_SYSTEM_FONTS_LOAD = '1';
const { createCanvas, loadImage } = require('./canvas/index.js');
const encode = require('./encoder.node');
const optimize = require('./scene-fast.cjs');
const LIVE = 0, SIM = 1, CYCLE = 2;
const climate = { winter: 0, beach: 1, fire: 2 };

// Slot 0 is software. Windows assigns each GPU a unique LUID for this session.
// The tray binds slots 3..254 to 64-bit DXGI LUIDs. Keep the high and low
// halves separate to preserve all bits, and reuse each object across frames.
function deviceTable(mapping) {
  const devices = new Array(255).fill(0);
  if (mapping) for (const entry of mapping.split(',')) {
    const matched = /^([1-9]\d{0,2}):([0-9a-f]{8})([0-9a-f]{8})$/i.exec(entry);
    if (!matched) throw Error('Invalid DXGI adapter mapping');
    const code = Number(matched[1]);
    if (code < 3 || code > 254 || devices[code]) throw Error('Invalid DXGI adapter slot');
    devices[code] = {code, high: parseInt(matched[2], 16), low: parseInt(matched[3], 16)};
  }
  return devices;
}

function simulationBadge(hud) {
  // Compact vector lettering stays readable after the panel's rotation.
  hud.save();
  hud.translate(240, 432);
  hud.fillStyle = '#101a2a';
  hud.strokeStyle = '#ffce69';
  hud.lineWidth = 1.3;
  hud.beginPath();
  hud.roundRect(-27, -11, 54, 22, 7);
  hud.fill();
  hud.stroke();
  hud.lineJoin = hud.lineCap = 'round';
  hud.lineWidth = 2.5;
  hud.beginPath();
  hud.moveTo(-9, -5.5);
  hud.lineTo(-16, -5.5);
  hud.lineTo(-17.5, -4);
  hud.lineTo(-17.5, -1);
  hud.lineTo(-16.5, 0);
  hud.lineTo(-10, 0);
  hud.lineTo(-9, 1);
  hud.lineTo(-9, 4);
  hud.lineTo(-10.5, 5.5);
  hud.lineTo(-17.5, 5.5);
  hud.moveTo(-3, -5.5);
  hud.lineTo(-3, 5.5);
  hud.moveTo(3, 5.5);
  hud.lineTo(3, -5.5);
  hud.lineTo(10, 2);
  hud.lineTo(17, -5.5);
  hud.lineTo(17, 5.5);
  hud.stroke();
  hud.restore();
}

function unavailable(hud, glass) {
  hud.drawImage(glass, 0, 0, 480, 480);
  hud.save();
  // Match the two readouts' luminous centre segments without faint digit outlines.
  for (const [center, tint] of [[152, '#71fbec'], [328, '#82caff']]) {
    const fill = hud.createLinearGradient(0, 342, 0, 362);
    fill.addColorStop(0, '#ffffff');
    fill.addColorStop(1, tint);
    hud.fillStyle = fill;
    hud.shadowColor = tint;
    hud.shadowBlur = 8;
    for (const x of [center - 39, center + 39]) {
      hud.beginPath();
      hud.moveTo(x - 32, 352);
      hud.lineTo(x - 22, 342);
      hud.lineTo(x + 22, 342);
      hud.lineTo(x + 32, 352);
      hud.lineTo(x + 22, 362);
      hud.lineTo(x - 22, 362);
      hud.closePath();
      hud.fill();
    }
  }
  hud.restore();
}

//
// At this fixed orientation one lookup tells the compute shader which four
// source pixels to combine. Use the canvas's *actual* float transform, even
// for 120 degrees. The ideal mathematical inverse can round differently.
function panelTransform(ctx, angle) {
  ctx.reset();
  ctx.fillStyle = 'black';
  ctx.fillRect(0, 0, 480, 480);
  ctx.beginPath();
  ctx.arc(240, 240, 240, 0, 2 * Math.PI);
  ctx.clip();
  ctx.translate(240, 240);
  ctx.rotate(angle * Math.PI / 180);
  ctx.translate(-240, -240);
}

function panelLookup(angle) {
  const test = createCanvas(480,480), source = createCanvas(480,480);
  const ctx = test.getContext('2d');
  source.data().fill(255);
  const reference = () => {
    panelTransform(ctx, angle);
    ctx.drawImage(source, 0, 0);
    return test.data();
  };
  // Reuse steady-state coverage of the antialiased clip, measured from a
  // pure white input after the first canvas draw.
  reference();
  const mask = reference();
  const transform = ctx.getTransform().inverse(), f = Math.fround;
  const [a,b,c,d,e,h] = ['a','b','c','d','e','f'].map(key => f(transform[key]));
  const quant = p => Math.min(479 * 65536, Math.max(0, Math.floor(f(p * 65536 + .5)) - 32768));
  const lut = new Uint32Array(480*480*2);
  for (let y=0, i=0; y<480; y++) {
    const ox=f((y+.5)*c + e), oy=f((y+.5)*d + h);
    for (let x=0; x<480; x++, i++) {
      const tx=quant(f((x+.5)*a + ox)), ty=quant(f((x+.5)*b + oy));
      lut[2*i] = (mask[i*4]<<24) | ((ty>>16)*480 + (tx>>16));
      lut[2*i+1] = (ty<<16) | (tx & 65535);
    }
  }
  return Buffer.from(lut.buffer);
}

async function renderer(angle=120, clock=performance, adapter=0, create) {
  const sim = join(__dirname, 'Sim');
  const source = ['houses', 'emergency', 'residents', 'lake', 'game']
    .map(unit => readFileSync(join(sim, unit + '.js'), 'utf8')).join('\n');
  // Load the village scripts together so they share a single simulation state.
  const VillageGame = Function('OffscreenCanvas', source + '\nreturn VillageGame;')(
    function OffscreenCanvas(w, h) { return createCanvas(w, h); }
  );
  const game = new VillageGame();
  optimize(game, createCanvas);
  const [glass, digits] = await Promise.all([
    loadImage(readFileSync(join(sim, 'glass.png'))),
    loadImage(readFileSync(join(sim, 'digits.png')))
  ]);
  const scene = createCanvas(480, 480), g = scene.getContext('2d');
  const dial = createCanvas(480, 480), panel = dial.getContext('2d');
  const overlay = createCanvas(480, 480), hud = overlay.getContext('2d');

  const sample = dial.encodeSync('jpeg', 83);
  const icc = sample.subarray(38, 22 + sample.readUInt16BE(22));
  if (sample.toString('ascii', 24, 35) !== 'ICC_PROFILE' || icc.readUInt32BE(0) !== icc.length)
    throw new Error('Unexpected canvas colour profile');

  let offload=null, lastFrame=false;
  function selectDevice(next) {
    if(offload)offload.close();
    offload=null;adapter=next;
    if (!next) return;
    try {offload=create(next,panelLookup(angle));}
    catch(error) {console.error(error.message);}
  }
  selectDevice(adapter);
  let last, oldCpu, oldGpu, oldMode = LIVE, tourTime = 0;
  let title = null;
  const frame = (cpu, gpu, mode, header, device=adapter) => {
    if(device!==adapter)selectDevice(device);
    const now = clock.now();
    const elapsed = last === undefined ? 0 : Math.min(.5, (now - last) / 1000);
    last = now;
    const stale = mode === LIVE && cpu === null;
    if (stale) {
      // Missing data breaks the continuous hold, including the gap before
      // the first stale frame. Keep animating the last accepted climate.
      game.w.target = game.w.goal;
      game.w.pendingSeconds = 0;
    }
    // Account for the elapsed interval with the previous reading, never
    // credit a newly observed band with time before its first sample.
    const steps = Math.ceil(elapsed * 60);
    const cycling = mode === CYCLE && oldMode === CYCLE;
    if (!cycling) tourTime = 0;
    for (let i = 0; i < steps; i++) {
      const dt = elapsed / steps;
      if (cycling) {
        tourTime = (tourTime + dt) % VillageGame.tourSeconds;
        game.temperatures(...VillageGame.tour(tourTime));
      }
      game.step(dt);
    }
    if (mode === CYCLE) [cpu, gpu] = VillageGame.tour(tourTime);
    if (!stale) game.temperatures(cpu, gpu);
    if (header.length === 12) {
      const { goal, target, pendingSeconds } = game.w;
      const remaining = (VillageGame.holdSeconds - pendingSeconds) * 1000;
      header[4] = climate[goal];
      header[5] = climate[target];
      header.writeUInt16LE(goal === target ? 0 : Math.max(1, Math.ceil(remaining - 1e-6)), 6);
      header[8] = Math.min(cpu ?? 0, 255);
      header[9] = Math.min(gpu ?? 0, 255);
      header[10] = mode;
      header[11] = 0;
    }
    const hudChanged=oldCpu !== cpu || oldGpu !== gpu || oldMode !== mode;
    if (hudChanged) {
      hud.clearRect(0, 0, 480, 480);
      if (stale) {
        unavailable(hud, glass);
      } else {
        game.drawPanel(hud, glass, digits);
      }
      if (title) hud.drawImage(title, 0, 0, 480, 80);
      if (mode !== LIVE) simulationBadge(hud);
      oldMode = mode;
      oldCpu = cpu;
      oldGpu = gpu;
    }
    let pixels=null;
    if(offload){
      try { pixels=offload.renderFrame(game,overlay,hudChanged); }
      catch(error) {console.error(error.message);}
      if (!pixels) {offload.close();offload=null;}
      else if (!lastFrame) {
        // Skia's first circular clip differs at the rim. Prime the software
        // panel so a later fallback has the same coverage as steady state.
        panelTransform(panel,angle);
        panel.drawImage(scene,0,0);
      }
    }
    if(!pixels) {
      g.reset();
      game.draw(g);
      g.drawImage(overlay, 0, 0);
      panelTransform(panel,angle);
      panel.drawImage(scene,0,0);
      pixels=dial.data();
    }
    lastFrame=true;
    if (header.length===12) header[11]=offload?adapter.code:0;
    return encode(pixels,icc);
  };
  // Replace only the static title. Force a HUD upload even when the
  // temperatures stay constant, without resetting weather or residents.
  frame.setTitle = async bytes => {
    if (bytes.toString('ascii',1,4) !== 'PNG' ||
        bytes.readUInt32BE(16) !== 960 || bytes.readUInt32BE(20) !== 160)
      throw Error('Invalid title image');
    title = await loadImage(bytes);
    oldCpu = undefined;
  };
  return frame;
}

async function main(load) {
  const controls = process.argv.slice(2).includes('--controls');
  const arg = process.argv.slice(2).find(x => x.startsWith('--angle='));
  const angle = arg ? Number(arg.slice(8)) : 120;
  if (!Number.isInteger(angle) || angle < 0 || angle >= 360) throw Error('Invalid angle');
  const deviceArg = process.argv.slice(2).find(x => x.startsWith('--device='));
  const adapters = process.argv.slice(2).find(x => x.startsWith('--adapters='));
  const devices = deviceTable(adapters?.slice(11));
  const preferred = deviceArg ? devices[Number(deviceArg.slice(9))] : devices[0];
  if (preferred === undefined) throw Error('Invalid device');
  const frame = await load(angle,performance,preferred);
  const { stdin, stdout } = process;
  stdout.write('READY\n');
  let line = '', titleBytes = null, filled = 0;
  for await (const chunk of stdin) {
    for (let at=0; at<chunk.length;) {
      if (titleBytes) {
        const count = chunk.copy(titleBytes, filled, at);
        at += count;
        filled += count;
        if (filled === titleBytes.length) {
          await frame.setTitle(titleBytes);
          titleBytes = null;
        }
        continue;
      }
      const byte = chunk[at++];
      if (byte !== 10) {
        if (line.length >= 24) throw Error('Overlong request');
        line += String.fromCharCode(byte);
        continue;
      }
      if (controls && line.startsWith('title ')) {
        // The next size bytes are one PNG, followed by the next request.
        // No text, filename or executable content crosses this channel.
        const size = Number(line.slice(6));
        if (!Number.isInteger(size) || size<24 || size>196608) throw Error('Invalid title size');
        titleBytes = Buffer.allocUnsafe(size);
        filled = 0;
        line = '';
        continue;
      }
      // An untagged pair ("37 25") is still a valid live frame. Consume
      // the slot only when followed by a full pair or a control word.
      const tag=controls && /^(\d{1,3}) +(?=\d{1,3} +\d|[a-z])/.exec(line);
      const device=tag?devices[Number(tag[1])]:preferred;
      if (device===undefined) throw Error('Invalid device');
      const request=(tag?line.slice(tag[0].length):line).trim();
      line = '';
      if (request === 'stop') return;
      const live = /^(\d{1,3}) +(\d{1,3})$/.exec(request);
      const sim = controls && /^sim +([1-9]\d{1,2}) +([1-9]\d{1,2})$/.exec(request);
      if (sim && (Number(sim[1])>130 || Number(sim[2])>130)) throw Error('Invalid simulated temperature');
      const mode = sim ? SIM : controls && request === 'cycle' ? CYCLE : LIVE;
      const pair = live || sim;
      if (!pair && mode === LIVE && request !== 'stale') throw Error('Invalid frame request');
      // Length always counts JPEG bytes only, excluding the optional status block.
      const header = Buffer.allocUnsafe(controls ? 12 : 4);
      const jpeg = frame(pair ? Number(pair[1]) : null, pair ? Number(pair[2]) : null, mode, header, device);
      header.writeInt32LE(jpeg.length);
      stdout.write(header);
      if (!stdout.write(jpeg)) await once(stdout, 'drain');
    }
  }
}

module.exports = renderer;
module.exports.main = main;
