'use strict';
const q=(s)=>document.querySelector(s);
const toggle=q('.nav-toggle'), nav=q('#navlinks');
toggle.addEventListener('click',()=>{const open=toggle.getAttribute('aria-expanded')!=='true';toggle.setAttribute('aria-expanded',String(open));nav.classList.toggle('open',open);toggle.setAttribute('aria-label',open?'Fermer le menu':'Ouvrir le menu')});
nav.addEventListener('click',e=>{if(e.target.closest('a')){nav.classList.remove('open');toggle.setAttribute('aria-expanded','false');toggle.setAttribute('aria-label','Ouvrir le menu')}});
document.addEventListener('keydown',e=>{if(e.key==='Escape'&&nav.classList.contains('open')){nav.classList.remove('open');toggle.setAttribute('aria-expanded','false');toggle.setAttribute('aria-label','Ouvrir le menu');toggle.focus()}});
document.addEventListener('pointerdown',e=>{if(nav.classList.contains('open')&&!nav.contains(e.target)&&!toggle.contains(e.target)){nav.classList.remove('open');toggle.setAttribute('aria-expanded','false');toggle.setAttribute('aria-label','Ouvrir le menu')}});
const scene=q('#scene'), motion=matchMedia('(prefers-reduced-motion: reduce)'), pointer=matchMedia('(pointer: fine)');
let frame=0, rx=0,ry=0;
function render(){scene.style.setProperty('--rx',rx+'deg');scene.style.setProperty('--ry',ry+'deg');frame=0}
scene.addEventListener('pointermove',e=>{if(motion.matches||!pointer.matches||e.pointerType!=='mouse')return;const r=scene.getBoundingClientRect();rx=(-(e.clientY-r.top)/r.height+.5)*12;ry=((e.clientX-r.left)/r.width-.5)*16;if(!frame)frame=requestAnimationFrame(render)});
scene.addEventListener('pointerleave',()=>{rx=ry=0;if(!frame)frame=requestAnimationFrame(render)});
const wave=q('[data-wave]');for(let i=0;i<36;i++){const bar=document.createElement('i');bar.style.setProperty('--h',(18+Math.abs(Math.sin(i*1.73)*Math.cos(i*.47))*82)+'%');wave?.append(bar)}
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
  if(typeof r.body==='string'&&r.body.trim()){
    const notes=q('[data-release-notes]');notes.replaceChildren();let list=null;
    for(const line of r.body.slice(0,8000).split(/\r?\n/)){
      if(!line.trim()){list=null;continue}
      if(/^\s*[-*] /.test(line)){
        if(!list){list=document.createElement('ul');notes.append(list)}
        const item=document.createElement('li');item.textContent=line.replace(/^\s*[-*] /,'');list.append(item);
      }else{list=null;const block=document.createElement(/^#{1,6}\s/.test(line)?'h4':'p');block.textContent=line.replace(/^#{1,6}\s+/,'');notes.append(block)}
    }
  }
 }catch{ /* Static verified release fallback remains available. */ }
}
getRelease();

/* Screenshots are rendered directly in HTML; JS only switches gallery tabs. */
const screenshots=[
 {file:'dashboard.webp',title:'Tableau de bord',description:'Tes clips, ton replay et ton profil de capture en un coup d’œil.',alt:'Tableau de bord ESALT Clip avec replay actif'},
 {file:'library.webp',title:'Bibliothèque de clips',description:'Retrouve tes moments, regarde tes clips et ajuste le mix audio.',alt:'Bibliothèque ESALT Clip et lecture d’un clip de jeu'},
 {file:'capture.webp',title:'Capture et replay',description:'Active le replay instantané ou gère tes enregistrements manuels.',alt:'Page Capture avec replay instantané et encodeur NVIDIA'},
 {file:'settings.webp',title:'Tes réglages',description:'Choisis ton encodeur, ta source vidéo, les FPS et la qualité.',alt:'Paramètres vidéo et performance ESALT Clip'},
 {file:'mixer.webp',title:'Mixeur audio',description:'Le jeu, Discord, Spotify et le micro sur des pistes séparées.',alt:'Détail du véritable mixeur audio multipiste ESALT Clip'}
];
const shotPath=s=>'assets/screenshots/'+s.file;
function initScreenshots(){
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
  const active=tabs[selected],rail=active.parentElement;
  if(rail&&rail.scrollWidth>rail.clientWidth){const bounds=rail.getBoundingClientRect(),tabBounds=active.getBoundingClientRect();if(tabBounds.left<bounds.left||tabBounds.right>bounds.right)rail.scrollLeft+=tabBounds.left-bounds.left-(rail.clientWidth-active.offsetWidth)/2;}
 }
 tabs.forEach((tab,i)=>{tab.addEventListener('click',()=>selectShot(i));tab.addEventListener('keydown',e=>{let next;if(e.key==='ArrowRight')next=selected+1;else if(e.key==='ArrowLeft')next=selected-1;else if(e.key==='Home')next=0;else if(e.key==='End')next=screenshots.length-1;else return;e.preventDefault();selectShot(next,true)})});
 q('#shot-prev').addEventListener('click',()=>selectShot(selected-1));
 q('#shot-next').addEventListener('click',()=>selectShot(selected+1));
 const screen=q('.gallery-screen');let touch=null;
 screen.addEventListener('touchstart',e=>{if(e.touches.length===1){const p=e.touches[0];touch={x:p.clientX,y:p.clientY}}else touch=null},{passive:true});
 screen.addEventListener('touchcancel',()=>touch=null,{passive:true});
 screen.addEventListener('touchend',e=>{if(!touch)return;const p=e.changedTouches[0];const dx=p.clientX-touch.x,dy=p.clientY-touch.y;touch=null;if(Math.abs(dx)>45&&Math.abs(dx)>Math.abs(dy)*1.5)selectShot(selected+(dx<0?1:-1))},{passive:true});
 selectShot(0);
 q('#screenshots').hidden=false;q('#gallery-nav').hidden=false;
}
initScreenshots();
