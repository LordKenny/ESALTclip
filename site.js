'use strict';
const q=(s)=>document.querySelector(s);
const toggle=q('.nav-toggle'), nav=q('#navlinks');
toggle.addEventListener('click',()=>{const open=toggle.getAttribute('aria-expanded')!=='true';toggle.setAttribute('aria-expanded',String(open));nav.classList.toggle('open',open);toggle.setAttribute('aria-label',open?'Fermer le menu':'Ouvrir le menu')});
nav.addEventListener('click',e=>{if(e.target.closest('a')){nav.classList.remove('open');toggle.setAttribute('aria-expanded','false');toggle.setAttribute('aria-label','Ouvrir le menu')}});
document.addEventListener('keydown',e=>{if(e.key==='Escape'&&nav.classList.contains('open')){nav.classList.remove('open');toggle.setAttribute('aria-expanded','false');toggle.setAttribute('aria-label','Ouvrir le menu');toggle.focus()}});
const scene=q('#scene'), motion=matchMedia('(prefers-reduced-motion: reduce)'), pointer=matchMedia('(pointer: fine)');
let frame=0, rx=0,ry=0;
function render(){scene.style.setProperty('--rx',rx+'deg');scene.style.setProperty('--ry',ry+'deg');frame=0}
scene.addEventListener('pointermove',e=>{if(motion.matches||!pointer.matches||e.pointerType!=='mouse')return;const r=scene.getBoundingClientRect();rx=(-(e.clientY-r.top)/r.height+.5)*12;ry=((e.clientX-r.left)/r.width-.5)*16;if(!frame)frame=requestAnimationFrame(render)});
scene.addEventListener('pointerleave',()=>{rx=ry=0;if(!frame)frame=requestAnimationFrame(render)});
const wave=q('[data-wave]');for(let i=0;i<36;i++){const bar=document.createElement('i');bar.style.setProperty('--h',(18+Math.abs(Math.sin(i*1.73)*Math.cos(i*.47))*82)+'%');wave.append(bar)}
async function getRelease(){
 try{
  const response=await fetch('https://api.github.com/repos/LordKenny/ESALTclip/releases/latest',{headers:{Accept:'application/vnd.github+json'},signal:AbortSignal.timeout(8000)});
  if(!response.ok)return;
  const r=await response.json();
  if(r.draft||r.prerelease||!/^v\d+\.\d+\.\d+$/.test(r.tag_name)||!Array.isArray(r.assets))return;
  const base='https://github.com/LordKenny/ESALTclip/releases/download/'+r.tag_name+'/';
  if(!r.assets.some(a=>a.name==='ESALTClip-win-x64.zip'&&a.size>0)||!r.assets.some(a=>a.name==='ESALTClip-win-x64.zip.sha256'&&a.size>0))return;
  document.querySelectorAll('[data-version]').forEach(n=>n.textContent=r.tag_name);
  document.querySelectorAll('[data-download]').forEach(n=>n.href=base+'ESALTClip-win-x64.zip');
  q('[data-checksum]').href=base+'ESALTClip-win-x64.zip.sha256';
  q('[data-release-title]').textContent=(r.name||'ESALT Clip '+r.tag_name).slice(0,200);
  if(typeof r.body==='string'&&r.body.trim())q('[data-release-notes]').textContent=r.body.slice(0,8000);
 }catch{ /* Static verified release fallback remains available. */ }
}
getRelease();
