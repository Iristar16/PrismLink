import { writeFileSync,readFileSync } from 'node:fs'
import { deflateSync,crc32 } from 'node:zlib'
import { execFileSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
process.chdir(fileURLToPath(new URL('.',import.meta.url)))
const u32=v=>{let n=Buffer.alloc(4); n.writeUInt32BE(v);return n}
const pngpart=(name,data)=>{let v=Buffer.concat([Buffer.from(name),data]); return Buffer.concat([u32(data.length),v,u32(crc32(v))])}
const w=1800,h=1032,p=Buffer.alloc(h*(w*3+1))
let seed=1245
const rnd=()=>((seed=1664525*seed+1013904223>>>0)/4294967296)
const { sin,cos,exp,pow,abs }=Math
const g=x=>exp(-x*x)
for(let i=0;i<w;i++){
  let x=i/w
  for(let j=0;j<h;j++){
    let y=j/h,v=(w*3+1)*j+1+i*3
    let b=g((x-.87)*1.8)*g((y-.7)*1.2)
    let r=11+8*x+10*b,gr=24+21*x+47*b,bl=63+40*x+125*b
    let mix=(cr,cg,cb,a)=>{r+=(cr-r)*a;gr+=(cg-gr)*a;bl+=(cb-bl)*a}
    let add=(cr,cg,cb,a)=>{r+=cr*a;gr+=cg*a;bl+=cb*a}
    let sky=g((x-.99)*4)*g((y-.12)*2)
    add(6,56,66,sky)
    for(let k=0;k<4;k++){
      let a=[.38,.21,.42,.54][k],t=[.7,.78,.85,.89][k]+a*sin([3.8,4.7,4.45,4.2][k]*x+[.65,-.92,.06,-1.14][k])
      if(k===0)t=.65+.31*sin(4.25*x-.69)-.1*x
      if(k===1)t=.67+.17*sin(6*x-.42)-.48*x*x
      if(k===2)t=.85+.15*sin(6*x-1.83)-.52*Math.pow(x,4.1)
      if(k===3)t=1.05-.30*sin(4*x+.8)-.3*x
      let d=y-t,spread=.10+.15*(1+sin(x*4+k*2)),f=d/spread
      let edge=g(d/.003),glow=g(d/.06),aura=g(d/.21)
      let u=k===1?g((x-.88)*3):k===3?g((x-.29)*5):g((x-.75)*3)
      const intensity=k===0?.66:k===3?.85:1
      if(d<0) {
        add(7,22,54,(aura*.5+glow*.5)*intensity)
      }else{
        let lum=exp(-f*2.6)
        mix(14+20*k,30+10*k,109+32*k,.98)
        mix(27,89,255,exp(-f*1.5))
        mix(23,242,255,lum*u)
        if(k===2)mix(119,106,255,.77*g((f-.25)*4))
        if(k===3)mix(7,22,81,.99*(1-lum))
        let strand=pow(.5+.5*cos(Math.sqrt(.05+f)*216),10)
        add(52,79,98,strand*lum*(.5+.6*u))
        add(22,33,45,g((f-.055)*36)*u)
      }
      add(66,75,80,(edge+.25*glow)*(.22+u)*intensity)
    }
    mix(9,22,67,.7*g(x*1.9)*g((y-.23)*2.3))
    let noise=(rnd()-.5)*4
    const byte=c=>Math.min(255,Math.max(0,c+noise))
    p[v]=byte(r);p[v+1]=byte(gr);p[v+2]=byte(bl)
  }
}
let sig=Buffer.from([137,80,78,71,13,10,26,10])
writeFileSync('../src/Assets/Stream.png', Buffer.concat([sig,pngpart('IHDR',Buffer.concat([u32(w),u32(h),Buffer.from([8,2,0,0,0])])),pngpart('IDAT',deflateSync(p)),pngpart('IEND',Buffer.alloc(0))]))
const mag=(...args)=>execFileSync('magick',args)
const png='../src/Assets/Mark.png'
mag('-background','none','Mark.svg','-depth','8','PNG32:'+png)
mag(png,'-define','icon:auto-resize=256,128,64,48,32,24,16','../src/Assets/PrismLink.ico')
const parts=[['ic07',128],['ic08',256],['ic09',512],['ic10',1024]].map(([id,k])=>{
 const raw=execFileSync('magick',[png,'-resize',k+'x'+k,'PNG32:-'])
 return Buffer.concat([Buffer.from(id),u32(raw.length+8),raw])
})
let all=Buffer.concat(parts)
writeFileSync('PrismLink.icns',Buffer.concat([Buffer.from("icns"),u32(all.length+8),all]))
