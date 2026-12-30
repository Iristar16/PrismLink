// Build the native icons and the high-DPI light field for the navigation column.
// Uses Node 24 and the same ImageMagick / librsvg pipeline as the desktop app.
import { writeFileSync } from 'node:fs'
import { deflateSync,crc32 } from 'node:zlib'
import { execFileSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
process.chdir(fileURLToPath(new URL('.',import.meta.url)))
const u32=v=>{let n=Buffer.alloc(4); n.writeUInt32BE(v);return n}
const pngpart=(name,data)=>{let v=Buffer.concat([Buffer.from(name),data]);return Buffer.concat([u32(data.length),v,u32(crc32(v))])}
const {sin,cos,exp,pow,abs,round,max,min}=Math
const g=x=>exp(-x*x)
const w=900,h=1320,p=Buffer.alloc(h*(w*3+1))
let seed=7345773
const rnd=()=>((seed=1664525*seed+1013904223>>>0)/4294967296)
const clamp=x=>max(0,min(1,x))
const smooth=x=>clamp(x)**2*(3-2*clamp(x))
// A band is a family of filaments. Modulating both its width and its
// lighting keeps the fine lines legible at different display scales.
for(let i=0;i<w;i++){
  const x=i/(w-1)
  for(let j=0;j<h;j++){
    const y=j/(h-1),v=(w*3+1)*j+1+i*3
    let r=15,b=45,gr=24
    const add=(cr,cg,cb,a)=>{r+=cr*a;gr+=cg*a;b+=cb*a}
    const tint=(cr,cg,cb,a)=>{r+=(cr-r)*a;gr+=(cg-gr)*a;b+=(cb-b)*a}
    add(15,32,106,g((x-1.1)*1.9)*g((y-.32)*3.8))
    add(23,18,103,g((x+.1)*1.7)*g((y-.72)*4.5))
    add(8,30,68,g((x-.48)*1.65)*g((y-.51)*4))
    function band(a,z,n,strength,col,glow,edge,fade) {
      const d=y-a,t=d/z
      add(...col,glow*(g(d*23)+.46*g(d*8)))
      if(t>=0 && t<=1) {
        const u=pow(t,.76)
        const phase=6.283185*(n*u+.12*sin(t*11))
        const wire=.27+(pow(.5+.5*cos(phase),4)-.27)*smooth((z-.08)/.18)
        const lum=pow(1-t,1.8)
        tint(14,26,80,fade*lum)
        add(...col,strength*lum*(.14+.75*wire+.32*g(t*9)))
      }
      add(137,192,255,edge*g(d*490))
      add(...col,.65*edge*g(d*130))
    }
    // Reflections and the far edge.
    band(.35+.177*sin(3.86*x+.1),.14+.07*cos(5*x),28,.45,[65,87,253],.065,.18,.15)
    band(.64-.45*x+.087*sin(5*x-.7),.31-.24*g((x-.43)*3),43,.58,[56,80,246],.12,.23,.33)
    // The bright fold passes from violet to blue to glacial cyan.
    const edge=.46+.112*sin(4.7*x-.44)-.094*x
    const shine=.5+.5*sin(5.8*x+2.76)
    band(edge,.237-.203*g((x-.28)*3.9),43,.96,[52+47*(1-x),82+84*x,235],.21,.43+.49*shine,.78)
    const top=.69-.35*x+.09*sin(5.6*x-1.3)
    const white=g((x-.72)*3.9)
    band(top,.254-.199*g((x-.73)*3.9),50,1.03,[58,108+105*white,255],.26,.39+.61*white,.82)
    const front=.69+.082*sin(4.6*x+.1)-.163*x
    band(front,.16+.065*sin(5.1*x-.7),30,.69,[115,84,250],.14,.41,.77)
    let power=smooth(y/.25)*smooth((1-y)/.23)
    tint(15,24,45,1-power)
    const grain=(rnd()-.5)*3.6*power
    const byte=c=>max(0,min(255,round(c+grain)))
    p[v]=byte(r);p[v+1]=byte(gr);p[v+2]=byte(b)
  }
}
const sig=Buffer.from([137,80,78,71,13,10,26,10])
writeFileSync('../src/Assets/Stream.png',Buffer.concat([sig,pngpart('IHDR',Buffer.concat([u32(w),u32(h),Buffer.from([8,2,0,0,0])])),pngpart('IDAT',deflateSync(p)),pngpart('IEND',Buffer.alloc(0))]))
const mag=(...args)=>execFileSync('magick',args,{maxBuffer:16*1024*1024})
const png='../src/Assets/Mark.png'
mag('-background','none','Mark.svg','-depth','8','-strip','PNG32:'+png)
mag(png,'-define','icon:auto-resize=256,128,64,48,32,24,16','../src/Assets/PrismLink.ico')
const parts=[['icp4',16],['icp5',32],['icp6',64],['ic07',128],['ic08',256],['ic09',512],['ic10',1024],['ic11',32],['ic12',64],['ic13',256],['ic14',512]].map(([id,k])=>{
 // Leave room around the tile in Finder and the Dock.
 const tile=round(k*.82)
 const raw=mag(png,'-resize',tile+'x'+tile,'-background','none','-gravity','center','-extent',k+'x'+k,'-strip','PNG32:-')
 return Buffer.concat([Buffer.from(id),u32(raw.length+8),raw])
})
let all=Buffer.concat(parts)
writeFileSync('PrismLink.icns',Buffer.concat([Buffer.from("icns"),u32(all.length+8),all]))
