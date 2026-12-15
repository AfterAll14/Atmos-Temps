'use strict';
// Production wire format, independent executable entry point. This module
// never reads sensors, drives the USB device or changes startup preferences.
const engine=require('./render.cjs');
const Vector=require('./vector.cjs');

class DrawList extends Vector {
  constructor(){
    super();
    this.instances=Buffer.from(this.data.buffer);
    this.paths=Buffer.from(this.points.buffer);
    this.uploads=new Array(4);
    this.first=true;
    this.pixels=Buffer.alloc(480*480*4);
  }
  layer(slot,canvas,y,changed){
    this.uploads[slot]=this.first||changed?canvas.data():null;
    if(this.count*32>=this.data.length)throw new RangeError('Too many village shapes');
    const i=this.count++*32, data=this.data;
    data.fill(0,i,i+32);
    data[i+1]=y;
    data[i+2]=480;
    data[i+3]=y+canvas.height;
    data[i+7]=6;
    data[i+12]=slot;
    data[i+13]=y;
  }
  renderFrame(game,overlay,changed){
    this.reset();
    game.drawNative(this);
    this.layer(3,overlay,0,changed);
    if(this.depth!==0)throw Error('Unbalanced drawing state');
    const ok=this.gpu.frame(this.instances,this.count,this.paths,this.pointCount,
      this.uploads[0],this.uploads[1],this.uploads[2],this.uploads[3],this.pixels);
    if(!ok)throw Error('D3D11 drawing or readback failed');
    this.first=false;
    return this.pixels;
  }
  close(){this.gpu.stop();}
}
function create(adapter,lookup){
  const list=new DrawList();
  list.gpu=require('./scene.node');
  if(!list.gpu.start(adapter,lookup))throw Error('Native village GPU unavailable');
  return list;
}
function native(angle,clock,adapter){return engine(angle,clock,adapter,create);}
module.exports=native;
if(require.main===module)engine.main(native).catch(e=>{console.error(e);process.exitCode=1;});
