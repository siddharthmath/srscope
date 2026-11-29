export class Pacer {
  constructor(onRelease, now=()=>performance.now()){this.onRelease=onRelease;this.now=now;this.queue=[];this.mode='Live';this.speed=1;this.last=-Infinity;this.timer=null;}
  enqueue(item){this.queue.push(item);this.pump();}
  setMode(mode){this.mode=mode;if(mode==='Live')this.pump();else clearTimeout(this.timer);}
  setSpeed(speed){this.speed=speed;this.pump();}
  step(){if(!this.queue.length)return false;this.release(this.queue.shift());return true;}
  pump(){clearTimeout(this.timer);if(this.mode!=='Live'||!this.queue.length)return;const gap=this.speed===0?0:150/this.speed, wait=Math.max(0,this.last+gap-this.now());if(wait===0){this.release(this.queue.shift());if(this.queue.length)this.pump();}else this.timer=setTimeout(()=>this.pump(),wait);}
  release(item){this.last=this.now();this.onRelease(item);}
}
