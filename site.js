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

/* Reveal the real product gallery only when its files have been uploaded.
   The existing site remains intact until then. */
const screenshots=[
 {file:'dashboard.webp',title:'Tableau de bord',description:'Tes clips, ton replay et ton profil de capture en un coup d’œil.',alt:'Tableau de bord ESALT Clip avec replay actif'},
 {file:'library.webp',title:'Bibliothèque de clips',description:'Retrouve tes moments, regarde tes clips et ajuste le mix audio.',alt:'Bibliothèque ESALT Clip et lecture d’un clip de jeu'},
 {file:'capture.webp',title:'Capture et replay',description:'Active le replay instantané ou gère tes enregistrements manuels.',alt:'Page Capture avec replay instantané et encodeur NVIDIA'},
 {file:'settings.webp',title:'Tes réglages',description:'Choisis ton encodeur, ta source vidéo, les FPS et la qualité.',alt:'Paramètres vidéo et performance ESALT Clip'},
 {file:'mixer.webp',title:'Mixeur audio',description:'Le jeu, Discord, Spotify et le micro sur des pistes séparées.',alt:'Détail du véritable mixeur audio multipiste ESALT Clip'}
];
const shotPath=s=>'assets/screenshots/'+s.file;
const preloadShot=s=>new Promise(resolve=>{const img=new Image();img.onload=()=>resolve(true);img.onerror=()=>resolve(false);img.src=shotPath(s)});
async function initScreenshots(){
 const loaded=await Promise.all(screenshots.map(preloadShot));
 if(loaded[0]){
  const hero=q('#hero-screenshot');
  hero.src=shotPath(screenshots[0]);hero.closest('.real-app').hidden=false;
  q('.stage > .app').hidden=true;
  scene.classList.add('has-real');
  q('.scene-note').textContent='Capture réelle · Présentation 3D';
  scene.setAttribute('aria-label','Capture réelle du tableau de bord ESALT Clip présentée en perspective interactive');
 }
 if(!loaded.every(Boolean))return;
 let selected=0;
 const tabs=Array.from(document.querySelectorAll('[data-shot]'));
 function selectShot(index,focus=false){
  selected=(index+screenshots.length)%screenshots.length;
  const shot=screenshots[selected],img=q('#shot-image');
  img.src=shotPath(shot);img.alt=shot.alt;
  q('#shot-title').textContent=shot.title;
  q('#shot-description').textContent=shot.description;
  q('#shot-zoom').href=shotPath(shot);
  q('#shot-count').textContent=String(selected+1).padStart(2,'0')+' / '+String(screenshots.length).padStart(2,'0');
  tabs.forEach((tab,i)=>{tab.setAttribute('aria-selected',String(i===selected));tab.tabIndex=i===selected?0:-1});
  q('#shot-panel').setAttribute('aria-labelledby',tabs[selected].id);
  if(focus)tabs[selected].focus();
 }
 tabs.forEach((tab,i)=>{tab.addEventListener('click',()=>selectShot(i));tab.addEventListener('keydown',e=>{let next;if(e.key==='ArrowRight')next=selected+1;else if(e.key==='ArrowLeft')next=selected-1;else if(e.key==='Home')next=0;else if(e.key==='End')next=screenshots.length-1;else return;e.preventDefault();selectShot(next,true)})});
 q('#shot-prev').addEventListener('click',()=>selectShot(selected-1));
 q('#shot-next').addEventListener('click',()=>selectShot(selected+1));
 selectShot(0);
 q('#screenshots').hidden=false;q('#gallery-nav').hidden=false;
}
initScreenshots();
