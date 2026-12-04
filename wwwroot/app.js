/* ScoutLink — interface */
const $=s=>document.querySelector(s);
const esc=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
let J=[],R=[],A=[],vue='talents',sel=null,fichier=null,cleOk=false;
let quota={restantes:0,maximum:100},version='1.2.0',simulation=true,afficherTout=false,cmp=[];
const F={q:'',pays:'',poste:'',age:99,tri:'score',suivis:false};
const coul=n=>n==='mediocre'?'var(--red)':'var(--accent)';
const sym=n=>n==='bon'?'▲':n==='mediocre'?'▼':'–';
const opts=(a,cur)=>a.map(([v,l])=>`<option value="${esc(v)}" ${String(v)===String(cur)?'selected':''}>${esc(l)}</option>`).join('');

let lang='fr';try{lang=localStorage.getItem('scoutlink_lang')||'fr'}catch{}
const TR={
  fr:{talents:'Talents',carriere:'Carrière',ajout:'Ajouter un joueur',reels:'Joueurs réels',comparer:'Comparer',style:'Style de jeu',aide:'Aide',
      hero:'Repérez les talents de demain, où qu\'ils soient.',
      heroP:'ScoutLink classe de jeunes joueurs du monde entier à partir de leurs vidéos et suit leur progression saison après saison.',
      analyser:'Analyser un nouveau joueur',rechercher:'Rechercher un joueur réel',exporter:'Exporter',importer:'Importer',
      alertes:'Alertes',notes:'Notes du joueur',commentaires:'Notes de scout',enregistrer:'Enregistrer',
      quota:'Requêtes API restantes',version:'Version',progression:'en bonne progression',pays:'pays représentés',
      joueurs:'joueurs référencés',suivis:'joueurs suivis',comparerTitre:'Comparateur de joueurs',
      footer:'Prototype de démonstration : les jeunes talents sont fictifs, les profils réels viennent de sources web, l\'analyse vidéo est simulée, le style de jeu vient d\'un OCR local et les notes restent modifiables.'},
  en:{talents:'Talents',carriere:'Career',ajout:'Add a player',reels:'Real players',comparer:'Compare',style:'Play style',aide:'Help',
      hero:'Find the talents of tomorrow, anywhere.',
      heroP:'ScoutLink ranks young players from around the world from their videos and tracks their progress season after season.',
      analyser:'Analyse a new player',rechercher:'Search a real player',exporter:'Export',importer:'Import',
      alertes:'Alerts',notes:'Player ratings',commentaires:'Scout notes',enregistrer:'Save',
      quota:'API requests left',version:'Version',progression:'showing good progress',pays:'countries',
      joueurs:'players listed',suivis:'followed players',comparerTitre:'Player comparison',
      footer:'Demo prototype: young talents are fictional, real profiles come from web sources, video analysis is simulated, play style comes from local OCR and ratings remain editable.'}
};
const t=k=>(TR[lang]&&TR[lang][k])||k;

/* Communication directe avec la fenêtre (plus de serveur HTTP). */
const pont=window.chrome&&window.chrome.webview;
let msgId=0;const attentes=new Map();
if(pont)pont.addEventListener('message',e=>{
  const r=e.data,a=attentes.get(r.id);if(!a)return;attentes.delete(r.id);
  if(r.ok){try{a.resolve(JSON.parse(r.corps))}catch{a.resolve(null)}}
  else{let m='Une erreur est survenue.';try{m=(JSON.parse(r.corps||'{}').erreur)||m}catch{}
    const er=new Error(m);er.status=r.status;a.reject(er)}
});
async function api(url,opt){
  opt=opt||{};
  if(!pont){
    const r=await fetch(url,opt);let d=null;try{d=await r.json()}catch{}
    if(!r.ok)throw new Error((d&&d.erreur)||'Une erreur est survenue.');return d;
  }
  const id=++msgId;
  return new Promise((resolve,reject)=>{
    attentes.set(id,{resolve,reject});
    pont.postMessage({id,url,method:opt.method||'GET',body:opt.body||''});
  });
}
const post=(url,body)=>api(url,{method:'POST',headers:{'Content-Type':'application/json'},body:body?JSON.stringify(body):undefined});

let tt;
function toast(m,err,action){
  const el=$('#toast');el.innerHTML='';el.append(document.createTextNode(m));
  if(action){const b=document.createElement('button');b.className='toast-btn';b.textContent=action.label;
    b.onclick=()=>{el.className='';action.fn()};el.append(b)}
  el.className='show'+(err?' err':'');clearTimeout(tt);tt=setTimeout(()=>el.className='',m.length>60?8000:3600);
}
function maj(j){const i=J.findIndex(x=>x.id===j.id);if(i>=0)J[i]=j;else J.push(j)}
function telecharger(nom,texte,type){
  const b=new Blob([texte],{type}),u=URL.createObjectURL(b),a=document.createElement('a');
  a.href=u;a.download=nom;a.click();setTimeout(()=>URL.revokeObjectURL(u),1500);
}
function csvCell(v){
  const s=v==null?'':String(v);
  return /[;"\n\r]/.test(s) ? '"'+s.replace(/"/g,'""')+'"' : s;
}

/* ---------- composants ---------- */
function avatar(j,t){
  const ini=j.nom.split(/\s+/).filter(Boolean).slice(0,2).map(s=>s[0].toUpperCase()).join('');
  return `<div class="av" style="width:${t}px;height:${t}px;font-size:${Math.round(t*.36)}px">${esc(ini)}${j.photo?`<img src="${esc(j.photo)}" alt="" onerror="this.remove()">`:''}</div>`;
}
function ring(v,t,n){
  const r=26,c=2*Math.PI*r,o=c*(1-(v||0)/100);
  return `<svg class="ring" width="${t}" height="${t}" viewBox="0 0 64 64"><circle cx="32" cy="32" r="${r}" class="rt"/><circle cx="32" cy="32" r="${r}" class="rv" style="stroke:${coul(n)};stroke-dasharray:${c};stroke-dashoffset:${o}" transform="rotate(-90 32 32)"/><text x="32" y="38" text-anchor="middle">${v||'n/d'}</text></svg>`;
}
const badge=j=>`<span class="badge ${j.niveau}">${sym(j.niveau)} ${esc(j.texteProgres)}</span>`;
function spark(j){
  const n=j.carriere.map(s=>s.note);
  if(n.length<2)return '<span class="note">1 saison</span>';
  const w=96,h=30,mn=Math.min(...n)-2,mx=Math.max(...n)+2;
  const p=n.map((v,i)=>[(i*(w/(n.length-1))).toFixed(1),(h-(v-mn)/(mx-mn||1)*h).toFixed(1)].join(',')).join(' ');
  return `<svg width="${w}" height="${h}" viewBox="0 0 ${w} ${h}"><polyline fill="none" style="stroke:${coul(j.niveau)}" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" points="${p}"/></svg>`;
}
const vide=m=>`<div class="vide">${m}</div>`;

function courbe(j){
  const s=j.carriere;if(!s.length)return vide('Ajoutez une saison pour voir l\'évolution.');
  const W=640,H=300,L=44,R_=24,T=36,B=38,mn=40,mx=100;
  const vals=s.map(x=>x.note),lab=s.map(x=>x.periode),proj=s.length>=2,reel=s.length;
  if(proj){vals.push(Math.min(99,vals[vals.length-1]+j.delta));lab.push('Projection')}
  const n=vals.length;
  const X=i=>n===1?L+(W-L-R_)/2:L+24+i*((W-L-R_-48)/(n-1));
  const Y=v=>T+(H-T-B)*(1-(Math.min(mx,Math.max(mn,v))-mn)/(mx-mn));
  const c=coul(j.niveau);
  let g='';for(let v=mn;v<=mx;v+=10)g+=`<line x1="${L}" x2="${W-R_}" y1="${Y(v)}" y2="${Y(v)}" class="gl"/><text x="${L-10}" y="${Y(v)+4}" text-anchor="end" class="ax">${v}</text>`;
  const pts=vals.map((v,i)=>[X(i),Y(v)]),real=pts.slice(0,reel);
  const area=real.length>1?`<path d="M${real[0][0]},${H-B} ${real.map(p=>`L${p[0]},${p[1]}`).join(' ')} L${real[real.length-1][0]},${H-B} Z" style="fill:${c};opacity:.15"/>`:'';
  let segs='';
  for(let i=1;i<n;i++){const cc=i>=reel-1?c:'var(--accent)';segs+=`<line x1="${pts[i-1][0]}" y1="${pts[i-1][1]}" x2="${pts[i][0]}" y2="${pts[i][1]}" style="stroke:${cc}" stroke-width="3.5" stroke-linecap="round" ${proj&&i===n-1?'stroke-dasharray="7 7"':''}/>`}
  let dots='';
  pts.forEach((p,i)=>{const pj=proj&&i===n-1,cc=i>=reel-1?c:'var(--accent)';
    dots+=`<circle cx="${p[0]}" cy="${p[1]}" r="7" stroke-width="3" style="stroke:${cc};fill:${pj?'var(--surface)':cc}"><title>${esc(lab[i])} : ${vals[i]}</title></circle><text x="${p[0]}" y="${p[1]-16}" text-anchor="middle" class="val" style="fill:${cc}">${vals[i]}</text><text x="${p[0]}" y="${H-12}" text-anchor="middle" class="ax">${esc(lab[i])}</text>`});
  return `<svg viewBox="0 0 ${W} ${H}" class="chart">${g}${area}${segs}${dots}</svg>`;
}
function barres(j){
  const s=j.carriere;if(!s.length)return vide('Ajoutez une saison pour voir les statistiques.');
  const W=640,H=300,L=44,R_=24,T=44,B=38;
  const pm=Math.max(4,...s.map(x=>Math.max(x.buts,x.passesDecisives)));
  const pas=pm<=10?2:pm<=25?5:pm<=60?10:pm<=150?25:50,mx=Math.ceil(pm/pas)*pas;
  const Y=v=>T+(H-T-B)*(1-v/mx);
  let g='';for(let v=0;v<=mx;v+=pas)g+=`<line x1="${L}" x2="${W-R_}" y1="${Y(v)}" y2="${Y(v)}" class="gl"/><text x="${L-10}" y="${Y(v)+4}" text-anchor="end" class="ax">${v}</text>`;
  const gw=(W-L-R_)/s.length,bw=Math.min(38,gw/3.2);let b='';
  s.forEach((x,i)=>{const cx=L+gw*(i+.5);
    b+=`<rect x="${cx-bw-3}" y="${Y(x.buts)}" width="${bw}" height="${H-B-Y(x.buts)}" rx="5" style="fill:var(--accent)"><title>${esc(x.periode)} : ${x.buts} buts</title></rect><text x="${cx-bw/2-3}" y="${Y(x.buts)-7}" text-anchor="middle" class="val" style="fill:var(--accent)">${x.buts}</text>`;
    b+=`<rect x="${cx+3}" y="${Y(x.passesDecisives)}" width="${bw}" height="${H-B-Y(x.passesDecisives)}" rx="5" style="fill:var(--alt)"><title>${esc(x.periode)} : ${x.passesDecisives} passes décisives</title></rect><text x="${cx+bw/2+3}" y="${Y(x.passesDecisives)-7}" text-anchor="middle" class="val" style="fill:var(--alt)">${x.passesDecisives}</text>`;
    b+=`<text x="${cx}" y="${H-12}" text-anchor="middle" class="ax">${esc(x.periode)}</text>`});
  const leg=`<rect x="${W-240}" y="10" width="12" height="12" rx="3" style="fill:var(--accent)"/><text x="${W-222}" y="21" class="ax">Buts</text><rect x="${W-170}" y="10" width="12" height="12" rx="3" style="fill:var(--alt)"/><text x="${W-152}" y="21" class="ax">Passes décisives</text>`;
  return `<svg viewBox="0 0 ${W} ${H}" class="chart">${g}${b}${leg}</svg>`;
}
function radar(j,cle){
  const A=[['Vitesse',j.vitesse],['Technique',j.technique],['Passes',j.passes],['Placement',j.placement]];
  const c=130,r=88,P=(i,v)=>{const a=-Math.PI/2+i*Math.PI/2;return[c+Math.cos(a)*r*v/100,c+Math.sin(a)*r*v/100]};
  const poly=v=>A.map((_,i)=>P(i,v).map(n=>n.toFixed(1)).join(',')).join(' ');
  const rings=[25,50,75,100].map(k=>`<polygon points="${poly(k)}" class="rg"/>`).join('');
  const axes=A.map((_,i)=>{const p=P(i,100);return `<line x1="${c}" y1="${c}" x2="${p[0]}" y2="${p[1]}" class="rg"/>`}).join('');
  const forme=A.map((a,i)=>P(i,a[1]).map(n=>n.toFixed(1)).join(',')).join(' ');
  const cc=cle||coul(j.niveau);
  const dots=A.map((a,i)=>{const p=P(i,a[1]);return `<circle cx="${p[0]}" cy="${p[1]}" r="4.5" style="fill:${cc}"/>`}).join('');
  const L=[[c,c-r-14,'middle'],[c+r+10,c+4,'start'],[c,c+r+26,'middle'],[c-r-10,c+4,'end']];
  const lab=A.map((a,i)=>`<text x="${L[i][0]}" y="${L[i][1]}" text-anchor="${L[i][2]}" class="rl">${a[0]} <tspan class="rv2">${a[1]}</tspan></text>`).join('');
  return `<svg viewBox="-50 0 360 275" class="radar">${rings}${axes}<polygon points="${forme}" stroke-width="2.5" style="fill:${cc};fill-opacity:.22;stroke:${cc}"/>${dots}${lab}</svg>`;
}
const aStats=j=>j.vitesse+j.technique+j.passes+j.placement>0;

/* ---------- navigation ---------- */
function aller(v,id){vue=v;if(id!==undefined)sel=id;afficherTout=false;render();window.scrollTo(0,0)}
function render(){
  document.querySelectorAll('#nav button').forEach(b=>b.classList.toggle('on',b.dataset.v===vue));
  ({talents,carriere,ajout,reels,comparer,style})[vue]();
}
document.querySelectorAll('#nav button').forEach(b=>b.onclick=()=>aller(b.dataset.v));
function setTheme(t){document.documentElement.dataset.theme=t;document.querySelectorAll('.themes button').forEach(b=>b.classList.toggle('on',b.dataset.t===t));try{localStorage.setItem('theme',t)}catch{}}
document.querySelectorAll('.themes button').forEach(b=>b.onclick=()=>setTheme(b.dataset.t));
function setLangue(l){lang=l;try{localStorage.setItem('scoutlink_lang',l)}catch{};appliquerLangue();render()}
function appliquerLangue(){
  document.documentElement.lang=lang;
  document.querySelectorAll('[data-i18n]').forEach(e=>{const k=e.dataset.i18n;if(TR[lang]&&TR[lang][k])e.textContent=TR[lang][k]});
  const b=$('#lang');if(b)b.textContent=lang.toUpperCase();
}
function ouvrirAide(){const m=$('#aide');if(m)m.classList.add('show')}
function fermerAide(){const m=$('#aide');if(m)m.classList.remove('show')}
function fermerAPropos(){const m=$('#apropos');if(m)m.classList.remove('show')}
async function apropos(){
  const m=$('#apropos');if(!m)return;
  m.classList.add('show');
  try{
    const d=await api('/api/apropos');
    $('#apropos-version').textContent=d.version||'';
    $('#apropos-simulation').textContent=d.simulation?'simulée (heuristique)':'réelle';
    $('#apropos-donnees').textContent=d.donnees||'';
    $('#apropos-systeme').textContent=d.systeme||'';
    $('#apropos-runtime').textContent=d.runtime||'';
  }catch(e){toast(e.message,true)}
}

/* ---------- page Talents ---------- */
function talents(){
  const pays=[...new Set(J.map(j=>j.pays).filter(Boolean))].sort();
  const ev=J.filter(j=>j.niveau!=='inconnu'),bons=ev.filter(j=>j.niveau==='bon').length;
  const kpi=(v,l)=>`<div class="kpi"><b>${v}</b><span>${l}</span></div>`;
  const alertes=A.length?`<div class="alertes"><b>⚠ ${t('alertes')}</b>${A.map(a=>`<span onclick="aller('carriere',${a.joueurId})">${esc(a.nom)} — ${esc(a.message)}</span>`).join('')}</div>`:'';
  $('#app').innerHTML=`
  ${alertes}
  <section class="hero">
    <svg viewBox="0 0 400 260"><rect x="10" y="10" width="380" height="240" rx="6"/><line x1="200" y1="10" x2="200" y2="250"/><circle cx="200" cy="130" r="38"/><rect x="10" y="80" width="56" height="100"/><rect x="334" y="80" width="56" height="100"/></svg>
    <h1>${esc(t('hero'))}</h1>
    <p>${esc(t('heroP'))}</p>
    <div class="row"><button class="btn" onclick="aller('ajout')">${esc(t('analyser'))}</button><button class="btn ghost" onclick="aller('reels')">${esc(t('rechercher'))}</button><button class="btn ghost" onclick="aller('comparer')">${esc(t('comparer'))}</button></div>
  </section>
  <div class="kpis">${kpi(J.length,t('joueurs'))}${kpi(pays.length,t('pays'))}${kpi(J.filter(j=>j.suivi).length,t('suivis'))}${kpi(ev.length?Math.round(bons/ev.length*100)+' %':'n/d',t('progression'))}</div>
  <div class="bar-s">
    <button class="btn small ghost" onclick="exporterCSV()">${esc(t('exporter'))} CSV</button>
    <button class="btn small ghost" onclick="exporterJSON()">${esc(t('exporter'))} JSON</button>
    <button class="btn small ghost" onclick="importerSauvegarde()">${esc(t('importer'))}</button>
    <button class="btn small ghost" id="btn-maj-web" onclick="majWeb()">MAJ web</button>
    <button class="btn small ghost" onclick="ouvrirStatutWeb()">Sources web</button>
    <button class="btn small ghost" id="btn-voix" onclick="basculerVoix()">🎤 Voix</button>
    <span class="note" id="etat-voix">${esc(t('version'))} ${esc(version)}</span>
  </div>
  <div class="filtres">
    <input class="in" type="search" aria-label="Rechercher" placeholder="Rechercher un joueur…" value="${esc(F.q)}" oninput="F.q=this.value;majListe()">
    <select class="in" aria-label="Pays" onchange="F.pays=this.value;majListe()">${opts([['','Tous les pays'],...pays.map(p=>[p,p])],F.pays)}</select>
    <select class="in" aria-label="Poste" onchange="F.poste=this.value;majListe()">${opts([['','Tous les postes'],['Gardien','Gardien'],['Défenseur','Défenseur'],['Milieu','Milieu'],['Attaquant','Attaquant']],F.poste)}</select>
    <select class="in" aria-label="Âge" onchange="F.age=+this.value;majListe()">${opts([[99,'Tous les âges'],[16,'16 ans maximum'],[18,'18 ans maximum'],[20,'20 ans maximum']],F.age)}</select>
    <select class="in" aria-label="Tri" onchange="F.tri=this.value;majListe()">${opts([['score','Trier par score'],['vitesse','Trier par vitesse'],['technique','Trier par technique'],['passes','Trier par passes'],['placement','Trier par placement']],F.tri)}</select>
    <label class="chk"><input type="checkbox" ${F.suivis?'checked':''} onchange="F.suivis=this.checked;majListe()"> Mes joueurs suivis</label>
  </div>
  <div id="liste" class="grille"></div>`;
  majListe();
}
function carte(j){
  return `<article class="pc" tabindex="0" onclick="aller('carriere',${j.id})" onkeydown="if(event.key==='Enter')aller('carriere',${j.id})">
    <button class="star ${j.suivi?'on':''}" aria-label="Suivre" title="${j.suivi?'Ne plus suivre':'Suivre'}" onclick="event.stopPropagation();suivre(${j.id})">★</button>
    <button class="cmp-btn ${cmp.includes(j.id)?'on':''}" title="Comparer" onclick="event.stopPropagation();ajouterComparaison(${j.id})">⇄</button>
    <div class="pc-top">${avatar(j,56)}<div class="pc-id"><h3>${esc(j.nom)}</h3><p>${esc(j.pays)} · ${j.age>0?j.age+' ans':'âge ?'}</p></div>${ring(j.score,58,j.niveau)}</div>
    <div class="pc-mid"><span class="tag">${esc(j.poste)}</span><span class="club">${esc(j.club)}</span></div>
    <div class="pc-bot">${spark(j)}${badge(j)}</div></article>`;
}
function majListe(){
  const cle={score:j=>j.score,vitesse:j=>j.vitesse,technique:j=>j.technique,passes:j=>j.passes,placement:j=>j.placement}[F.tri];
  const q=F.q.toLowerCase();
  const l=J.filter(j=>(!F.pays||j.pays===F.pays)&&(!F.poste||j.poste===F.poste)&&j.age<=F.age&&(!F.suivis||j.suivi)&&(!q||j.nom.toLowerCase().includes(q)))
    .sort((a,b)=>cle(b)-cle(a)||a.nom.localeCompare(b.nom));
  const visible=afficherTout?l:l.slice(0,50);
  $('#liste').innerHTML=(visible.length?visible.map(carte).join(''):vide('Aucun joueur ne correspond à ces filtres.'))+
    (l.length>50?`<div class="vide"><button class="btn ghost" onclick="afficherTout=true;majListe()">Afficher les ${l.length} joueurs</button></div>`:'');
}
async function suivre(id){try{maj(await post(`/api/joueurs/${id}/suivre`));render()}catch(e){toast(e.message,true)}}
function ajouterComparaison(id){
  if(cmp.includes(id))cmp=cmp.filter(x=>x!==id);
  else{if(cmp.length>=3){toast('3 joueurs maximum.',true);return}cmp.push(id)}
  toast(cmp.length+' joueur(s) sélectionné(s).');
  if(vue==='talents')majListe();
  if(vue==='comparer')render();
}
async function exporterCSV(){
  const cols=['id','nom','pays','age','poste','club','vitesse','technique','passes','placement','score','niveau','suivi'];
  const lignes=[cols.join(';'),...J.map(j=>cols.map(c=>csvCell(j[c])).join(';'))];
  telecharger('scoutlink-joueurs.csv','\uFEFF'+lignes.join('\r\n'),'text/csv;charset=utf-8;');
}
async function exporterJSON(){try{const d=await api('/api/export');telecharger('scoutlink-sauvegarde.json',JSON.stringify(d,null,2),'application/json')}catch(e){toast(e.message,true)}}
function importerSauvegarde(){
  const i=document.createElement('input');i.type='file';i.accept='.json,application/json';
  i.onchange=async()=>{const f=i.files[0];if(!f)return;
    try{const texte=await f.text();const r=await api('/api/import',{method:'POST',body:texte});J=await api('/api/joueurs');toast(r.joueurs+' joueurs importés.');render()}
    catch(e){toast(e.message,true)}};
  i.click();
}

/* ---------- page Carrière ---------- */
async function chargerStyleCarriere(joueurId){
  const el=$('#carriere-style'); if(!el) return;
  try{
    const s=await api('/api/style-jeu/synthese?joueurId='+joueurId);
    if(!s.nb){el.innerHTML='<div class="card"><h4 class="gr-h">Style de jeu</h4><p class="note">Aucune fiche de style liée à ce joueur. <button class="btn small ghost" onclick="aller(\'style\')">Ouvrir Style de jeu</button></p></div>';return}
    const tend=k=>{const t=s.tendances?.[k];return t==='hausse'?' ↑':t==='baisse'?' ↓':' →'};
    el.innerHTML=`<div class="card"><h4 class="gr-h">Style de jeu (consolidé)</h4><p class="note">${s.nb} fiche(s) · ${s.matchs} match(s) · ${esc(s.dateDebut||'')} → ${esc(s.dateFin||'')}</p>${barresStyle(s.indicateurs)}<p class="note" style="margin:6px 0 0">${esc(s.indicateurs?.resume||'')}</p><p class="note">Tendances : ${INDICATEURS_STYLE.map(([k,l])=>esc(l)+tend(k)).join(' · ')}</p>${profilComparaison(s.profil)}<div style="margin-top:10px"><button class="btn small ghost" onclick="aller('style')">Ouvrir Style de jeu</button></div></div>`;
  }catch(e){el.innerHTML=`<p class="note" style="color:var(--red)">${esc(e.message)}</p>`}
}
function carriere(){
  if(!J.length){$('#app').innerHTML=vide('Aucun joueur pour le moment. Ajoutez-en un.');return}
  const j=J.find(x=>x.id===sel)||J[0];sel=j.id;
  const liste=J.slice().sort((a,b)=>a.nom.localeCompare(b.nom));
  const lignes=j.carriere.length?j.carriere.map((s,i)=>`<tr><td>${esc(s.periode)}</td><td>${esc(s.club)}</td><td>${s.matchs}</td><td>${s.buts}</td><td>${s.passesDecisives}</td><td><b>${s.note}</b></td><td><button class="x" aria-label="Supprimer la saison" title="Supprimer cette saison" onclick="supprimerSaison(${j.id},${i})">✕</button></td></tr>`).join(''):`<tr><td colspan="7" class="note">Aucune saison enregistrée. Ajoutez la première ci-dessous.</td></tr>`;
  const commentaires=(j.commentaires||[]).slice().reverse().map(c=>`<li><span class="note">${esc(c.date)}</span> ${esc(c.texte)}</li>`).join('');
  $('#app').innerHTML=`
  <label class="sel">Joueur <select class="in" aria-label="Choisir un joueur" onchange="sel=+this.value;render()">${liste.map(x=>`<option value="${x.id}" ${x.id===sel?'selected':''}>${esc(x.nom)}</option>`).join('')}</select></label>
  <div class="car">
    <aside class="card profil">
      <div style="display:grid;place-items:center">${avatar(j,110)}</div>
      <h2>${esc(j.nom)}</h2>
      <p>${esc(j.pays)} · ${j.age>0?j.age+' ans':'âge inconnu'} · ${esc(j.poste)}</p>
      <p>${esc(j.club)}</p>
      <div style="margin:14px 0">${badge(j)}</div>
      ${aStats(j)?radar(j):`<div style="display:grid;place-items:center;gap:8px;margin:10px 0">${ring(j.score,90,j.niveau)}<span class="note">Profil réel : les qualités détaillées ne sont pas fournies par la source.</span></div>`}
      <form class="form" onsubmit="enregistrerNotes(event,${j.id})">
        <h4 style="grid-column:1/-1;font-size:14px;color:var(--muted)">${esc(t('notes'))}</h4>
        <label>Vitesse<input class="in" name="vitesse" type="number" min="0" max="100" value="${j.vitesse}"></label>
        <label>Technique<input class="in" name="technique" type="number" min="0" max="100" value="${j.technique}"></label>
        <label>Passes<input class="in" name="passes" type="number" min="0" max="100" value="${j.passes}"></label>
        <label>Placement<input class="in" name="placement" type="number" min="0" max="100" value="${j.placement}"></label>
        <button class="btn small" type="submit">${esc(t('enregistrer'))}</button>
      </form>
      <div class="acts">
        ${j.reel?`<button class="btn" onclick="importer(${j.id})">Importer les saisons précédentes</button>
                  <button class="btn ghost" onclick="definirIdApi(${j.id})">Définir l'ID API</button>`:''}
        <button class="btn ${j.suivi?'ghost':''}" onclick="suivre(${j.id})">${j.suivi?'★ Joueur suivi':'☆ Suivre ce joueur'}</button>
        <button class="btn danger small" onclick="supprimerJoueur(${j.id})">Retirer ce joueur</button>
      </div>
    </aside>
    <div>
      <div class="duo"><div class="card gr"><h4>Évolution de la note</h4>${courbe(j)}</div><div class="card gr"><h4>Buts et passes décisives</h4>${barres(j)}</div></div>
      <div class="card">
        <table><tr><th>Saison</th><th>Club</th><th>Matchs</th><th>Buts</th><th>Passes déc.</th><th>Note</th><th></th></tr>${lignes}</table>
        <form class="form" onsubmit="ajouterSaison(event,${j.id})">
          <label>Saison<input class="in" name="periode" placeholder="2026-27"></label>
          <label>Club<input class="in l" name="club" placeholder="${esc(j.club)}"></label>
          <label>Matchs<input class="in" name="matchs" type="number" min="0" value="0"></label>
          <label>Buts<input class="in" name="buts" type="number" min="0" value="0"></label>
          <label>Passes déc.<input class="in" name="passes" type="number" min="0" value="0"></label>
          <label>Note (0 = auto)<input class="in" name="note" type="number" min="0" max="100" value="0"></label>
          <button class="btn" type="submit">Ajouter la saison</button>
        </form>
      </div>
      <div id="carriere-style" style="margin-top:18px"><p class="note">Chargement du style…</p></div>
      <div class="card" style="margin-top:18px">
        <h4 style="font-size:15px;color:var(--muted);text-transform:uppercase;margin-bottom:8px">${esc(t('commentaires'))}</h4>
        ${commentaires?`<ul class="commentaires">${commentaires}</ul>`:'<p class="note">Aucune note pour le moment.</p>'}
        <form class="form" onsubmit="ajouterCommentaire(event,${j.id})">
          <label style="flex:1">Observation<input class="in l" name="texte" placeholder="Ex : excellent contrôle orienté du pied gauche" style="width:100%"></label>
          <button class="btn small" type="submit">Ajouter</button>
        </form>
      </div>
    </div>
  </div>`;
}
async function ajouterSaison(e,id){
  e.preventDefault();const f=e.target;
  try{maj(await post(`/api/joueurs/${id}/saisons`,{periode:f.periode.value.trim(),club:f.club.value.trim(),matchs:+f.matchs.value||0,buts:+f.buts.value||0,passesDecisives:+f.passes.value||0,note:+f.note.value||0}));toast('Saison ajoutée.');render()}
  catch(x){toast(x.message,true)}
}
async function enregistrerNotes(e,id){
  e.preventDefault();const f=e.target;
  try{maj(await post(`/api/joueurs/${id}/notes`,{vitesse:+f.vitesse.value,technique:+f.technique.value,passes:+f.passes.value,placement:+f.placement.value}));toast('Notes enregistrées.');render()}
  catch(x){toast(x.message,true)}
}
async function ajouterCommentaire(e,id){
  e.preventDefault();const f=e.target;
  try{maj(await post(`/api/joueurs/${id}/commentaires`,{texte:f.texte.value}));toast('Note ajoutée.');render()}
  catch(x){toast(x.message,true)}
}
async function definirIdApi(id){
  const j=J.find(x=>x.id===id);const valeur=prompt('ID API-Football de '+j.nom+' :',j.idApi||'');
  if(valeur===null)return;
  try{maj(await post(`/api/joueurs/${id}/idapi`,{idApi:valeur}));toast('ID enregistré.');render()}catch(e){toast(e.message,true)}
}
async function importer(id){
  if(!cleOk){toast('Ajoutez d\'abord votre clé API-Football dans l\'onglet Joueurs réels.',true);aller('reels');return}
  toast('Import des saisons en cours…');
  try{
    const r=await post(`/api/joueurs/${id}/importer`);
    maj(r.joueur);
    toast(r.importees+' saison(s) importée(s).'+(r.avertissement?' Note : '+r.avertissement:''));
    sel=id;if(vue==='carriere')render();
  }catch(x){toast(x.message,true)}
}
async function supprimerSaison(id,i){
  if(!confirm('Supprimer cette saison ?'))return;
  try{maj(await api(`/api/joueurs/${id}/saisons/${i}`,{method:'DELETE'}));render()}catch(x){toast(x.message,true)}
}
async function supprimerJoueur(id){
  const j=J.find(x=>x.id===id);if(!confirm(`Retirer ${j.nom} de votre liste ?`))return;
  const copie=JSON.parse(JSON.stringify(j)),index=J.indexOf(j);
  try{
    await api(`/api/joueurs/${id}`,{method:'DELETE'});
    J.splice(index,1);sel=null;aller('talents');
    toast('Joueur retiré.',false,{label:'Annuler',fn:async()=>{
      try{maj(await post('/api/joueurs/restaurer',copie));toast('Joueur restauré.');render()}catch(e){toast(e.message,true)}
    }});
  }catch(x){toast(x.message,true)}
}

/* ---------- page Ajouter un joueur ---------- */
function ajout(){
  fichier=null;
  $('#app').innerHTML=`<div class="ajout">
    <form class="card" onsubmit="analyser(event)">
      <h3 style="font-size:24px;margin-bottom:14px">Nouveau joueur</h3>
      <label class="drop" id="drop" ondragover="event.preventDefault();this.classList.add('over')" ondragleave="this.classList.remove('over')" ondrop="deposer(event)">
        <input type="file" accept="video/*" aria-label="Vidéo du joueur" onchange="choisir(this.files[0])">
        <div id="dropc"><b style="color:var(--text)">Déposez la vidéo du joueur ici</b><br><span class="note">ou cliquez pour parcourir (match ou entraînement)</span></div>
      </label>
      <div class="fg">
        <label class="full">Nom du joueur<input class="in" name="nom"></label>
        <label>Pays<input class="in" name="pays" placeholder="Cameroun"></label>
        <label>Âge<input class="in" name="age" type="number" min="12" max="25" value="16"></label>
        <label>Poste<select class="in" name="poste"><option>Attaquant</option><option>Milieu</option><option>Défenseur</option><option>Gardien</option></select></label>
        <label>Club actuel<input class="in" name="club" placeholder="Académie locale"></label>
      </div>
      <button class="btn" type="submit" style="width:100%">Analyser la vidéo et ajouter</button>
    </form>
    <div class="card res" id="resultat"><div><h3 style="font-size:24px">Résultat de l'analyse</h3><p class="note">Le score et le profil du joueur s'afficheront ici.</p></div></div>
  </div>`;
}
function deposer(e){e.preventDefault();e.currentTarget.classList.remove('over');if(e.dataTransfer.files[0])choisir(e.dataTransfer.files[0])}
function choisir(f){
  if(!f)return;fichier=f;
  $('#dropc').innerHTML=`<video src="${URL.createObjectURL(f)}" muted controls></video><br><span class="note">${esc(f.name)}</span>`;
}
async function analyser(e){
  e.preventDefault();const f=e.target;
  if(!f.nom.value.trim()||!f.pays.value.trim()){toast('Entrez au moins le nom et le pays du joueur.',true);return}
  const res=$('#resultat');
  res.innerHTML=`<div class="scan"><div class="laser"></div><b>Analyse de la vidéo en cours…</b><div class="prog"><i></i></div><span class="note">Vitesse, technique, passes, placement</span></div>`;
  await new Promise(r=>setTimeout(r,1900));
  try{
    const j=await post('/api/joueurs',{nom:f.nom.value.trim(),pays:f.pays.value.trim(),age:+f.age.value,poste:f.poste.value,club:f.club.value.trim(),video:fichier?fichier.name:'',taille:fichier?fichier.size:0});
    J.push(j);
    res.innerHTML=`<div><h3 style="font-size:26px">${esc(j.nom)}</h3><p class="note" style="margin:0 0 6px">${esc(j.pays)} · ${j.age} ans · ${esc(j.poste)}</p><div style="display:grid;place-items:center">${ring(j.score,96,'bon')}</div>${radar(j)}<div style="display:flex;gap:10px;justify-content:center;margin-top:8px"><button class="btn" onclick="aller('carriere',${j.id})">Ouvrir la fiche</button><button class="btn ghost" onclick="aller('talents')">Voir le classement</button></div><p class="note" style="margin-top:12px">${simulation?'Analyse simulée : ':'Analyse réelle : '}vous pouvez corriger les quatre notes dans la fiche du joueur.</p></div>`;
    toast('Joueur ajouté.');
  }catch(x){res.innerHTML=`<div class="note">${esc(x.message)}</div>`;toast(x.message,true)}
}

/* ---------- page Joueurs réels ---------- */
function reels(){
  $('#app').innerHTML=`
  ${cleOk?'':`<div class="card" style="margin-bottom:18px">
    <h3 style="font-size:24px;margin-bottom:6px">Activer l'historique des saisons</h3>
    <p class="note" style="margin:0 0 14px">Créez un compte gratuit sur api-football.com (100 requêtes/jour), copiez votre clé API et collez-la ici. Sans clé, la recherche utilise TheSportsDB et vous saisissez les saisons à la main.</p>
    <form class="bar-s" onsubmit="enregistrerCle(event)">
      <input class="in" id="ck" style="flex:1;min-width:240px" placeholder="Collez votre clé API-Football">
      <button class="btn" type="submit">Enregistrer la clé</button>
    </form></div>`}
  <div class="card" style="margin-bottom:18px">
    <h3 style="font-size:24px;margin-bottom:6px">Rechercher un vrai joueur</h3>
    <p class="note" style="margin:0 0 14px">${cleOk?'Source : API-Football, historique activé.':'Source : TheSportsDB (profil seulement).'} ${esc(t('quota'))} : <b>${quota.restantes}/${quota.maximum}</b></p>
    <form class="bar-s" onsubmit="chercher(event)">
      <input class="in" id="rq" style="flex:1;min-width:240px" placeholder="Nom du joueur (ex : Messi)">
      <button class="btn" type="submit">Rechercher en ligne</button>
    </form>
    <div id="rstat" class="note"></div>
  </div>
  <div id="rliste" class="grille">${R.map(carteReelle).join('')}</div>`;
}
function carteReelle(j,i){
  return `<article class="pc" style="cursor:default"><div class="pc-top">${avatar(j,64)}<div class="pc-id"><h3>${esc(j.nom)}</h3><p>${esc(j.pays)} · ${j.age>0?j.age+' ans':'âge ?'}</p></div></div>
  <div class="pc-mid"><span class="tag">${esc(j.poste)}</span><span class="club">${esc(j.club)}</span></div>
  <button class="btn" style="width:100%" onclick="ajouterReel(${i})">Ajouter et suivre</button></article>`;
}
async function chercher(e){
  e.preventDefault();const q=$('#rq').value.trim();
  if(!q){toast('Tapez le nom d\'un joueur, par exemple Messi.',true);return}
  $('#rstat').textContent='Recherche en ligne…';
  try{
    R=await api('/api/recherche?nom='+encodeURIComponent(q));
    $('#rstat').textContent=R.length?R.length+' joueur(s) trouvé(s).':'Aucun joueur de football trouvé. Essayez l\'orthographe anglaise, sans accents.';
    $('#rliste').innerHTML=R.map(carteReelle).join('');
    try{quota=await api('/api/quota')}catch{}
  }catch(x){$('#rstat').textContent=x.message;toast(x.message,true)}
}
async function enregistrerCle(e){
  e.preventDefault();const k=$('#ck').value.trim();
  if(!k){toast('Collez votre clé API-Football.',true);return}
  try{await post('/api/config',{cle:k});cleOk=true;toast('Clé enregistrée et chiffrée : historique activé.');reels()}
  catch(x){toast(x.message,true)}
}
async function ajouterReel(i){
  const r=R[i];
  try{
    const j=await post('/api/joueurs/reel',{nom:r.nom,pays:r.pays,age:r.age,poste:r.poste,club:r.club,idExterne:r.idExterne,idApi:r.idApi,photo:r.photo});
    maj(j);toast(r.nom+' ajouté.');
    sel=j.id;vue='carriere';render();window.scrollTo(0,0);
    if(cleOk&&j.idApi&&!j.carriere.length)importer(j.id);
  }catch(x){toast(x.message,true)}
}

/* ---------- comparateur ---------- */
function comparer(){
  cmp=cmp.filter(id=>J.some(j=>j.id===id)).slice(0,3);
  const options=J.slice().sort((a,b)=>a.nom.localeCompare(b.nom))
    .map(j=>`<option value="${j.id}" ${cmp.includes(j.id)?'selected':''}>${esc(j.nom)}</option>`).join('');
  $('#app').innerHTML=`<h2 style="font-size:30px;margin-bottom:6px">${esc(t('comparerTitre'))}</h2>
  <p class="note" style="margin:0 0 16px">Sélectionnez jusqu'à 3 joueurs dans la liste, ou utilisez le bouton ⇄ sur les cartes.</p>
  <div class="card"><select class="in" id="cmp" multiple style="width:100%;min-height:140px" onchange="syncComparaison()">${options}</select>
  <div class="row" style="margin-top:14px"><button class="btn" onclick="syncComparaison()">Comparer</button><button class="btn ghost" onclick="cmp=[];render()">Effacer</button></div></div>
  <div id="cmpres" style="margin-top:18px"></div>`;
  afficherComparaison();
}
function syncComparaison(){
  const selEl=$('#cmp');
  if(selEl){
    const ids=[...selEl.selectedOptions].map(o=>+o.value).slice(0,3);
    cmp=ids;
    if(selEl.selectedOptions.length>3){
      [...selEl.options].forEach(o=>o.selected=cmp.includes(+o.value));
      toast('3 joueurs maximum.',true);
    }
  }
  afficherComparaison();
}
function afficherComparaison(){
  const joueurs=cmp.map(id=>J.find(j=>j.id===id)).filter(Boolean);
  const res=$('#cmpres'); if(!res) return;
  res.innerHTML=joueurs.length?`<div class="grille">${joueurs.map((j,i)=>`
    <div class="card"><div style="display:grid;place-items:center">${avatar(j,72)}</div>
    <h3 style="text-align:center;font-size:22px;margin:8px 0">${esc(j.nom)}</h3>
    <div style="display:grid;place-items:center">${ring(j.score,80,j.niveau)}</div>
    ${radar(j,['#22c55e','#3b82f6','#f59e0b'][i%3])}
    <p style="text-align:center" class="note">${esc(j.pays)} · ${esc(j.poste)} · score ${j.score}</p>
    <div style="display:flex;justify-content:center;margin-top:8px"><button class="btn small ghost" onclick="ajouterComparaison(${j.id})">Retirer</button></div></div>`).join('')}</div>`:vide('Choisissez au moins un joueur.');
}

/* ---------- page Style de jeu (FIFA / EA FC) ---------- */
const INDICATEURS_STYLE=[['construction','Construction'],['pression','Pression'],['possession','Possession'],['transition','Transition'],['finition','Finition'],['creativite','Créativité'],['discipline','Discipline']];
const STAT_LABELS={possession:'Possession',duelsGagnes:'Duels gagnés',precisionPasses:'Précision des passes',passesReussies:'Passes réussies',passes:'Passes',precisionTirs:'Précision des tirs',tirsCadres:'Tirs cadrés',tirs:'Tirs',tacles:'Tacles',interceptions:'Interceptions',fautes:'Fautes',cartons:'Cartons',corners:'Corners',horsJeu:'Hors-jeu',arrets:'Arrêts',xg:'xG',buts:'Buts',dribbles:'Dribbles',distance:'Distance'};
const libelleStat=k=>STAT_LABELS[k]||k;
let etatOcr={disponible:null,langues:[],langue:'',delaiSecondes:5,zone:{x:0,y:0,largeur:0,hauteur:0}};
let styleSessions=[],dernierOcr=null,dernierOcrInd=null,dernierProfil=null,styleFiltreJoueur=0,parametresApp=null;
function barresStyle(ind){ind=ind||{};return `<div class="jauge-liste">${INDICATEURS_STYLE.map(([k,l])=>{const v=Math.max(0,Math.min(100,Math.round(+ind[k]||0)));return `<div class="jauge-ligne"><span>${esc(l)}</span><div class="jauge"><i style="width:${v}%"></i></div><b>${v}</b></div>`;}).join('')}</div>`;}
function profilComparaison(profil){if(!profil?.comparaisons?.length) return '';const lignes=profil.comparaisons.map(c=>{const on=c.profil===profil.plusProche;const ecarts=INDICATEURS_STYLE.map(([k])=>{const d=(c.ecarts&&c.ecarts[k])||0;return `<span class="ecart ${d>0?'pos':d<0?'neg':'nul'}">${d>0?'+':''}${d}</span>`;}).join('');return `<tr${on?' class="profil-top"':''}><td><b>${esc(c.profil)}</b>${on?' <span class="tag" style="color:var(--accent)">le plus proche</span>':''}</td><td style="text-align:right"><b>${c.similitude}%</b></td><td class="ecarts">${ecarts}</td></tr>`;}).join('');return `<details style="margin-top:12px"><summary class="note">Profil le plus proche : <b>${esc(profil.plusProche||'?')}</b></summary><table style="margin-top:8px"><tr><th>Profil</th><th>Similitude</th><th>Écarts</th></tr>${lignes}</table></details>`;}
function style(){const joueurOpts='<option value="0">Tous les joueurs</option>'+J.slice().sort((a,b)=>a.nom.localeCompare(b.nom)).map(j=>`<option value="${j.id}" ${+styleFiltreJoueur===j.id?'selected':''}>${esc(j.nom)}</option>`).join('');const zone=etatOcr.zone||{};const ztxt=zone.largeur>0?`${zone.largeur}×${zone.hauteur} à (${zone.x},${zone.y})`:'écran entier';
$('#app').innerHTML=`<h2 style="font-size:30px;margin-bottom:6px">Style de jeu</h2><p class="note" style="margin:0 0 16px">Capture l'écran de statistiques FIFA / EA FC, lit les chiffres en OCR Windows local, compare aux profils de référence, et consolide les fiches par joueur. Raccourci : Ctrl+Shift+O.</p>
<div class="card" style="margin-bottom:18px"><h4 class="gr-h">Capture d'écran (OCR local)</h4><div id="ocr-etat" class="note">Vérification du moteur OCR…</div>
<div class="fg"><label>Côté de votre équipe<select class="in" id="ocr-cote"><option value="droite">Droite</option><option value="gauche">Gauche</option></select></label><label>Délai avant capture (s)<input class="in" id="ocr-delai" type="number" min="0" max="15" value="${etatOcr.delaiSecondes||5}"></label><label>Zone OCR<div class="note" id="ocr-zone-txt">${esc(ztxt)}</div></label></div>
<div style="display:flex;gap:10px;flex-wrap:wrap;margin-top:10px"><button class="btn" type="button" id="btn-ocr" onclick="lancerOcr(event)">Capturer l'écran</button><button class="btn ghost" type="button" onclick="selectionnerZoneOcr()">Sélectionner une zone</button><button class="btn ghost" type="button" onclick="effacerZoneOcr()">Écran entier</button><button class="btn ghost" type="button" onclick="ouvrirParametres()">Paramètres</button></div><div id="ocr-resultat"></div></div>
<div class="duo"><div class="card"><h4 class="gr-h">Évaluation manuelle</h4><form id="style-form" onsubmit="enregistrerStyle(event)"><input type="hidden" name="joueurId" value="0"><div class="fg"><label class="full">Joueur ScoutLink<input class="in" name="nomJoueur" list="style-joueurs" placeholder="Nom du joueur" required oninput="majJoueurStyle(this.value)"><datalist id="style-joueurs">${J.map(j=>`<option value="${esc(j.nom)}"></option>`).join('')}</datalist><span class="note" id="style-joueur-lie">Saisie libre ; choisissez un joueur existant pour lier la fiche.</span></label><label>Jeu<input class="in" name="jeu" value="FIFA / EA FC"></label><label>Plateforme<input class="in" name="plateforme" placeholder="PS5, Xbox, PC…"></label><label>Matchs analysés<input class="in" name="matchs" type="number" min="0" max="999" value="1"></label></div><div class="fg">${INDICATEURS_STYLE.map(([k,l])=>`<label>${esc(l)}<input class="in" name="${k}" type="number" min="0" max="100" value="60"></label>`).join('')}</div><label class="full" style="display:grid;gap:5px;color:var(--muted);font-size:12px;font-weight:600">Commentaire<textarea class="in" name="commentaire" rows="2" style="width:100%;resize:vertical"></textarea></label><div style="display:flex;gap:10px;flex-wrap:wrap;margin-top:12px"><button class="btn" type="submit">Enregistrer l'évaluation</button><button class="btn ghost" type="button" onclick="chargerSyntheseStyle()">Voir synthèse joueur</button></div></form><div id="style-synthese" style="margin-top:14px"></div></div>
<div class="card"><div class="fiche-tete"><h4 class="gr-h" style="margin:0">Fiches enregistrées</h4><div style="display:flex;gap:8px;flex-wrap:wrap"><select class="in small" onchange="styleFiltreJoueur=+this.value;chargerSessions()">${joueurOpts}</select><button class="btn small ghost" type="button" onclick="exporterStyles()">Exporter JSON</button><button class="btn small ghost" type="button" onclick="importerStyles()">Importer</button></div></div><div id="style-sessions" class="note">Chargement…</div></div></div>`;chargerOcr();chargerSessions();}
async function chargerOcr(){try{etatOcr=await api('/api/style-jeu/ocr');const el=$('#ocr-etat');if(!el)return;const zone=etatOcr.zone;const z=zone&&zone.largeur>0?` · zone ${zone.largeur}×${zone.hauteur}`:' · écran entier';el.innerHTML=etatOcr.disponible?'Moteur OCR Windows prêt'+esc(z)+'.':'<b style="color:var(--red)">OCR indisponible.</b> Installez une langue d\'OCR dans Windows.';const zt=$('#ocr-zone-txt');if(zt)zt.textContent=zone&&zone.largeur>0?`${zone.largeur}×${zone.hauteur} à (${zone.x},${zone.y})`:'écran entier';}catch(e){const el=$('#ocr-etat');if(el)el.textContent='OCR indisponible : '+e.message;}}
function majJoueurStyle(nom){const f=$('#style-form');if(!f)return;const n=normaliserNom(nom);const j=J.find(x=>normaliserNom(x.nom)===n);f.joueurId.value=j?j.id:0;const info=$('#style-joueur-lie');if(info)info.textContent=j?`Lié à ${j.nom} (#${j.id})`:'Saisie libre ; choisissez un joueur existant pour lier la fiche.';}
function ocrStyle(){lancerOcr();}
async function lancerOcr(e){if(e&&e.preventDefault)e.preventDefault();const btn=$('#btn-ocr'),res=$('#ocr-resultat');if(!res)return;const cote=$('#ocr-cote')?.value||'droite';const delai=Math.max(0,Math.min(15,+($('#ocr-delai')?.value||0)));const zone=(etatOcr.zone&&etatOcr.zone.largeur>0)?etatOcr.zone:null;if(btn)btn.disabled=true;const debut=Date.now();res.innerHTML=`<div class="scan" style="padding:20px 0"><b>Préparez l'écran FIFA / EA FC…</b><div class="prog"><i></i></div><span class="note" id="ocr-compte">Capture dans ${delai} s.</span></div>`;const t=setInterval(()=>{const el=$('#ocr-compte');if(!el)return;const reste=Math.max(0,delai-Math.round((Date.now()-debut)/1000));el.textContent=reste>0?('Capture dans '+reste+' s…'):'Capture et lecture en cours…';},250);try{const corps={cote,delaiSecondes:delai,apercu:true};if(zone){corps.zoneX=zone.x;corps.zoneY=zone.y;corps.zoneLargeur=zone.largeur;corps.zoneHauteur=zone.hauteur;}afficherOcr(await post('/api/style-jeu/ocr',corps));}catch(x){res.innerHTML=`<p class="note" style="color:var(--red)">${esc(x.message)}</p>`;toast(x.message,true);}finally{clearInterval(t);if(btn)btn.disabled=false;}}
function afficherOcr(r){const res=$('#ocr-resultat');if(!res)return;const ind=r.indicateurs||{};dernierOcr=r;dernierOcrInd=ind;dernierProfil=null;const avert=(r.avertissements||[]).map(a=>`<li>${esc(a)}</li>`).join('');const stats=Object.entries(r.stats||{}).map(([k,v])=>`<tr><td>${esc(libelleStat(k))}</td><td style="text-align:right"><b>${v}</b></td></tr>`).join('');res.innerHTML=`<div style="margin-top:16px"><div style="display:flex;gap:14px;align-items:center;flex-wrap:wrap;margin-bottom:6px"><span class="tag" style="color:${r.ok?'var(--accent)':'var(--red)'}">${r.ok?'OCR réussi':'À vérifier'}</span><span class="note">Côté : ${esc(r.cote||'')} · confiance ${r.confiance??0} %</span>${r.imageBase64?'<button class="btn small ghost" onclick="enregistrerCaptureOcr()">Enregistrer la capture</button>':''}</div>${barresStyle(ind)}<p class="note" style="margin:8px 0 0">${esc(ind.resume||'')}</p>${avert?`<ul class="note" style="margin:10px 0 0;padding-left:20px;color:var(--red)">${avert}</ul>`:''}<div style="display:flex;gap:10px;flex-wrap:wrap;margin-top:12px"><button class="btn small" onclick="remplirStyle(dernierOcrInd)">Recopier dans le formulaire</button><button class="btn small ghost" onclick="comparerProfilOcr()">Comparer aux profils</button>${stats?`<button class="btn small ghost" onclick="this.nextElementSibling.hidden=!this.nextElementSibling.hidden">Voir les stats lues</button><div hidden style="flex-basis:100%"><table>${stats}</table></div>`:''}</div><div id="ocr-profil"></div>${r.texte?`<details style="margin-top:10px"><summary class="note">Texte OCR brut</summary><pre class="note" style="white-space:pre-wrap;max-height:200px;overflow:auto">${esc(r.texte)}</pre></details>`:''}${r.imageBase64?`<details style="margin-top:10px" open><summary class="note">Aperçu de la capture</summary><img src="data:image/png;base64,${r.imageBase64}" style="max-width:100%;border:1px solid var(--line);border-radius:10px;margin-top:8px"></details>`:''}</div>`;}
function enregistrerCaptureOcr(){if(!dernierOcr?.imageBase64){toast('Aucune capture.',true);return}const a=document.createElement('a');a.href='data:image/png;base64,'+dernierOcr.imageBase64;a.download='scoutlink-ocr-capture.png';a.click();}
async function comparerProfilOcr(){if(!dernierOcrInd){toast('Aucune analyse OCR.',true);return}try{const profils=await api('/api/style-jeu/profils');const comps=(profils||[]).map(p=>{let ecart=0;const ecarts={};for(const [k] of INDICATEURS_STYLE){const d=(+dernierOcrInd[k]||0)-(+p.indicateurs?.[k]||0);ecarts[k]=d;ecart+=Math.abs(d);}ecart=Math.round(ecart/INDICATEURS_STYLE.length);return {profil:p.profil,similitude:Math.max(0,100-ecart),ecarts};}).sort((a,b)=>b.similitude-a.similitude);dernierProfil={plusProche:comps[0]?.profil,comparaisons:comps};const el=$('#ocr-profil');if(el)el.innerHTML=profilComparaison(dernierProfil);}catch(e){toast(e.message,true)}}
function remplirStyle(ind){const f=$('#style-form');if(!f||!ind)return;for(const [k] of INDICATEURS_STYLE){if(f[k]&&ind[k]!=null)f[k].value=ind[k];}if(dernierOcr?.confiance!=null)f.dataset.ocrConfiance=String(dernierOcr.confiance);toast('Indicateurs OCR recopiés.');f.scrollIntoView({behavior:'smooth'});}
async function enregistrerStyle(e){e.preventDefault();const f=e.target;majJoueurStyle(f.nomJoueur.value);const corps={nomJoueur:f.nomJoueur.value.trim(),jeu:f.jeu.value.trim()||'FIFA / EA FC',plateforme:f.plateforme.value.trim(),matchs:+f.matchs.value||0,construction:+f.construction.value||0,pression:+f.pression.value||0,possession:+f.possession.value||0,transition:+f.transition.value||0,finition:+f.finition.value||0,creativite:+f.creativite.value||0,discipline:+f.discipline.value||0,commentaire:f.commentaire.value.trim(),tags:[],joueurId:+f.joueurId.value||0,confianceOcr:f.dataset.ocrConfiance?+f.dataset.ocrConfiance:null};if(!corps.nomJoueur){toast('Indiquez le nom du joueur.',true);return}try{const r=await post('/api/style-jeu',corps);toast('Évaluation enregistrée (score '+r.score+').');f.dataset.ocrConfiance='';chargerSessions();if(corps.joueurId)chargerSyntheseStyle(corps.joueurId);}catch(x){toast(x.message,true)}}
async function chargerSessions(){const el=$('#style-sessions');if(!el)return;try{const q=styleFiltreJoueur?('?joueurId='+styleFiltreJoueur):'';styleSessions=await api('/api/style-jeu'+q);if(!styleSessions.length){el.innerHTML='<p class="note">Aucune évaluation enregistrée.</p>';return;}el.innerHTML=styleSessions.map(s=>`<div class="style-fiche"><div style="display:flex;justify-content:space-between;gap:8px;align-items:flex-start"><div><b>${esc(s.nomJoueur)}</b>${s.joueurId?` <span class="tag">lié #${s.joueurId}</span>`:' <span class="tag" style="color:var(--muted)">non lié</span>'}<div class="note">${esc(s.jeu||'')}${s.plateforme?' · '+esc(s.plateforme):''} · ${esc(s.date)} · ${s.matchs||1} match(s)</div></div><div style="display:flex;gap:8px;align-items:center">${ring(s.indicateurs.score,52,s.indicateurs.score>=70?'bon':'inconnu')}<button class="x" title="Supprimer" onclick="supprimerStyle(${s.id})">✕</button></div></div>${barresStyle(s.indicateurs)}<p class="note" style="margin:6px 0 0">${esc(s.indicateurs.resume||'')}${s.profil?.plusProche?' · Profil proche : '+esc(s.profil.plusProche):''}</p>${profilComparaison(s.profil)}</div>`).join('');}catch(e){el.innerHTML=`<p class="note" style="color:var(--red)">${esc(e.message)}</p>`;}}
async function chargerSyntheseStyle(joueurId){const f=$('#style-form');const id=joueurId|| +(f?.joueurId?.value||styleFiltreJoueur||0);const el=$('#style-synthese');if(!el)return;if(!id){el.innerHTML='<p class="note">Sélectionnez un joueur ScoutLink existant pour voir sa synthèse.</p>';return}try{const s=await api('/api/style-jeu/synthese?joueurId='+id);if(!s.nb){el.innerHTML='<p class="note">Aucune fiche pour ce joueur.</p>';return}const tend=k=>{const t=s.tendances?.[k];return t==='hausse'?' ↑':t==='baisse'?' ↓':' →'};el.innerHTML=`<div class="card" style="padding:14px;background:var(--surface2)"><h4 class="gr-h">Synthèse consolidée</h4><p class="note">${s.nb} fiche(s) · ${s.matchs} match(s) · ${esc(s.dateDebut||'')} → ${esc(s.dateFin||'')}</p>${barresStyle(s.indicateurs)}<p class="note" style="margin:6px 0 0">${esc(s.indicateurs?.resume||'')}</p><p class="note">Tendances : ${INDICATEURS_STYLE.map(([k,l])=>esc(l)+tend(k)).join(' · ')}</p>${profilComparaison(s.profil)}</div>`; }catch(e){el.innerHTML=`<p class="note" style="color:var(--red)">${esc(e.message)}</p>`}}
async function supprimerStyle(id){if(!confirm('Supprimer cette évaluation ?'))return;try{await api('/api/style-jeu/'+id,{method:'DELETE'});toast('Évaluation supprimée.');chargerSessions();}catch(e){toast(e.message,true)}}
async function exporterStyles(){try{const r=await api('/api/style-jeu/exporter');telecharger('scoutlink-style-jeu.json',r.json||'[]','application/json');toast('Fiches exportées.');}catch(e){toast(e.message,true)}}
function importerStyles(){const i=document.createElement('input');i.type='file';i.accept='.json,application/json';i.onchange=async()=>{const f=i.files&&i.files[0];if(!f)return;try{await post('/api/style-jeu/importer',{json:await f.text()});toast('Fiches importées.');chargerSessions();}catch(e){toast(e.message,true)}};i.click();}
function selectionnerZoneOcr(){let m=$('#modal-zone-ocr');if(!m){m=document.createElement('div');m.id='modal-zone-ocr';m.className='modal';document.body.append(m)}m.innerHTML=`<div class="modal-card" style="max-width:760px"><button class="x" style="float:right" onclick="fermerZoneOcr()" aria-label="Fermer">✕</button><h3>Sélectionner la zone OCR</h3><p class="note">Capturez un aperçu, puis dessinez un rectangle autour des statistiques. La zone est mémorisée.</p><div style="display:flex;gap:10px;flex-wrap:wrap;margin:10px 0"><button class="btn small" onclick="apercuZoneOcr()">Capturer un aperçu</button><button class="btn small ghost" onclick="sauverZoneOcr()">Mémoriser la zone</button><button class="btn small ghost" onclick="fermerZoneOcr()">Fermer</button></div><div id="zone-ocr-wrap" style="position:relative;display:inline-block;max-width:100%;border:1px solid var(--line)"><canvas id="zone-ocr-canvas" style="max-width:100%;display:block"></canvas><div id="zone-ocr-rect" style="position:absolute;border:2px solid var(--accent);background:rgba(34,197,94,.12);display:none;pointer-events:none"></div></div><p class="note" id="zone-ocr-info"></p></div>`;m.classList.add('show');m.dataset.x=etatOcr.zone?.x||0;m.dataset.y=etatOcr.zone?.y||0;m.dataset.w=etatOcr.zone?.largeur||0;m.dataset.h=etatOcr.zone?.hauteur||0;}
function fermerZoneOcr(){const m=$('#modal-zone-ocr');if(m)m.classList.remove('show')}
async function apercuZoneOcr(){const info=$('#zone-ocr-info');if(info)info.textContent="Capture de l'écran…";try{const r=await post('/api/style-jeu/ocr',{cote:'droite',delaiSecondes:0,apercu:true});if(!r.imageBase64){toast('Aperçu indisponible.',true);return}const img=new Image();img.onload=()=>{const c=$('#zone-ocr-canvas'),rect=$('#zone-ocr-rect');c.width=img.width;c.height=img.height;c.getContext('2d').drawImage(img,0,0);let start=null;c.onmousedown=e=>{const b=c.getBoundingClientRect();start={x:(e.clientX-b.left)*c.width/b.width,y:(e.clientY-b.top)*c.height/b.height};};c.onmousemove=e=>{if(!start)return;const b=c.getBoundingClientRect();dessinerRectZone(start.x,start.y,(e.clientX-b.left)*c.width/b.width-start.x,(e.clientY-b.top)*c.height/b.height,c,rect)};c.onmouseup=e=>{if(!start)return;const b=c.getBoundingClientRect();dessinerRectZone(start.x,start.y,(e.clientX-b.left)*c.width/b.width-start.x,(e.clientY-b.top)*c.height/b.height,c,rect,true);start=null;};if(info)info.textContent='Dessinez un rectangle sur les statistiques.';};img.src='data:image/png;base64,'+r.imageBase64;}catch(e){toast(e.message,true)}}
function dessinerRectZone(x,y,w,h,c,rect,commit){const rx=Math.max(0,Math.round(Math.min(x,x+w))),ry=Math.max(0,Math.round(Math.min(y,y+h)));const rw=Math.round(Math.abs(w)),rh=Math.round(Math.abs(h));const b=c.getBoundingClientRect(),sx=b.width/c.width,sy=b.height/c.height;rect.style.display='block';rect.style.left=(rx*sx)+'px';rect.style.top=(ry*sy)+'px';rect.style.width=(rw*sx)+'px';rect.style.height=(rh*sy)+'px';const m=$('#modal-zone-ocr');if(m){m.dataset.x=rx;m.dataset.y=ry;m.dataset.w=rw;m.dataset.h=rh;}if(commit){const info=$('#zone-ocr-info');if(info)info.textContent=`Zone : ${rw}×${rh} à (${rx},${ry})`;}}
async function sauverZoneOcr(){const m=$('#modal-zone-ocr');if(!m)return;const z={x:+m.dataset.x||0,y:+m.dataset.y||0,largeur:+m.dataset.w||0,hauteur:+m.dataset.h||0};if(z.largeur<40||z.hauteur<40){toast('Dessinez une zone plus grande.',true);return}try{const r=await post('/api/config',{parametres:{ocrZoneX:z.x,ocrZoneY:z.y,ocrZoneLargeur:z.largeur,ocrZoneHauteur:z.hauteur}});parametresApp=r.parametres;etatOcr.zone=z;const zt=$('#ocr-zone-txt');if(zt)zt.textContent=`${z.largeur}×${z.hauteur} à (${z.x},${z.y})`;toast('Zone OCR mémorisée.');fermerZoneOcr();chargerOcr();}catch(e){toast(e.message,true)}}
async function effacerZoneOcr(){try{await post('/api/config',{parametres:{ocrZoneX:0,ocrZoneY:0,ocrZoneLargeur:0,ocrZoneHauteur:0}});etatOcr.zone={x:0,y:0,largeur:0,hauteur:0};const zt=$('#ocr-zone-txt');if(zt)zt.textContent='écran entier';toast('Capture en écran entier.');chargerOcr();}catch(e){toast(e.message,true)}}
async function ouvrirParametres(){try{if(!parametresApp)parametresApp=(await api('/api/config')).parametres;}catch(e){toast(e.message,true);return}const p=parametresApp||{};let m=$('#modal-param');if(!m){m=document.createElement('div');m.id='modal-param';m.className='modal';m.onclick=e=>{if(e.target===m)fermerParametres()};document.body.append(m)}m.innerHTML=`<div class="modal-card" style="max-width:700px"><button class="x" style="float:right" onclick="fermerParametres()" aria-label="Fermer">✕</button><h3>Paramètres</h3><form onsubmit="sauverParametres(event)" class="fg"><label>Timeout web (s)<input class="in" name="timeoutWebSecondes" type="number" min="5" max="120" value="${p.timeoutWebSecondes??15}"></label><label>Délai OCR (s)<input class="in" name="ocrDelaiSecondes" type="number" min="0" max="15" value="${p.ocrDelaiSecondes??5}"></label><label>Langue OCR<input class="in" name="ocrLangue" value="${esc(p.ocrLangue||'fr-FR')}"></label><label>Football-Data saison<input class="in" name="footballDataSaison" type="number" min="2000" max="2100" value="${p.footballDataSaison||2026}"></label><label>Football-Data compétition<input class="in" name="footballDataCompetition" value="${esc(p.footballDataCompetition||'PL')}"></label><label>Clé Football-Data<input class="in" name="cleFootballData" placeholder="${p.cleFootballDataConfiguree?'Clé déjà configurée (laisser vide pour garder)':'Coller la clé'}"></label><label class="chk"><input type="checkbox" name="sourceTheSportsDbActive" ${p.sourceTheSportsDbActive!==false?'checked':''}> TheSportsDB active</label><label class="chk"><input type="checkbox" name="sourceWikipediaActive" ${p.sourceWikipediaActive!==false?'checked':''}> Wikipedia active</label><label class="chk"><input type="checkbox" name="sourceWikidataActive" ${p.sourceWikidataActive!==false?'checked':''}> Wikidata active</label><label class="chk"><input type="checkbox" name="sourceFootballDataActive" ${p.sourceFootballDataActive?'checked':''}> Football-Data active</label><div style="grid-column:1/-1;display:flex;gap:10px;flex-wrap:wrap"><button class="btn" type="submit">Enregistrer</button><button class="btn ghost" type="button" onclick="fermerParametres()">Annuler</button></div></form></div>`;m.classList.add('show');}
function fermerParametres(){const m=$('#modal-param');if(m)m.classList.remove('show')}
async function sauverParametres(e){e.preventDefault();const f=e.target;const p={timeoutWebSecondes:+f.timeoutWebSecondes.value,ocrDelaiSecondes:+f.ocrDelaiSecondes.value,ocrLangue:f.ocrLangue.value.trim(),footballDataSaison:+f.footballDataSaison.value,footballDataCompetition:f.footballDataCompetition.value.trim(),sourceTheSportsDbActive:f.sourceTheSportsDbActive.checked,sourceWikipediaActive:f.sourceWikipediaActive.checked,sourceWikidataActive:f.sourceWikidataActive.checked,sourceFootballDataActive:f.sourceFootballDataActive.checked};if(f.cleFootballData.value.trim())p.cleFootballData=f.cleFootballData.value.trim();try{const r=await post('/api/config',{parametres:p});parametresApp=r.parametres;toast('Paramètres enregistrés.');fermerParametres();chargerOcr();}catch(err){toast(err.message,true)}}

/* ---------- démarrage ---------- */
function jsLog(m){if(pont)pont.postMessage({id:0,url:'/log',method:'POST',body:String(m)})}
window.onerror=(m,s,l,c,e)=>{console.error(m,e);jsLog('JS erreur : '+m);toast('Une erreur est survenue : '+m,true)};
window.onunhandledrejection=e=>{const m=(e.reason&&e.reason.message)||String(e.reason);const s=(e.reason&&e.reason.stack)||'';console.error(m,s);jsLog('JS rejet : '+m+' | '+s.split('\n').slice(0,3).join(' '));toast(m,true)};
(async()=>{
  appliquerLangue();
  let theme='stade';try{theme=localStorage.getItem('theme')||'stade'}catch{}
  setTheme(theme);
  try{J=await api('/api/joueurs')}catch(e){toast(e.message,true)}
  try{cleOk=(await api('/api/config')).cleConfiguree}catch{}
  try{A=await api('/api/alertes')}catch{}
  try{const v=await api('/api/version');version=v.version;simulation=v.simulation}catch{}
  try{quota=await api('/api/quota')}catch{}
  try{etatVoix=await api('/api/voix')}catch{}
  const av=$('#aide-version');if(av)av.textContent=version;
  render();
  majEtatVoix();
  try{
    const maj=await api('/api/miseajour');
    if(maj.disponible)toast('Version '+esc(maj.version)+' disponible.',false,
      maj.url?{label:'Voir',fn:()=>window.open(maj.url,'_blank','noopener')}:undefined);
  }catch{}
  try{if(!localStorage.getItem('scoutlink_aide_vue')){ouvrirAide();localStorage.setItem('scoutlink_aide_vue','1')}}catch{}
})();


/* ---------- commande vocale + MAJ web ---------- */
let etatVoix={disponible:false,ecoute:false,dernierTexte:'',derniereCommande:'',culture:'',erreur:''};
const PHRASES_VOIX = [
  {cat:'Navigation', phrases:['ouvrir talents', 'ouvrir carrière', 'ajouter un joueur', 'ouvrir joueurs réels', 'ouvrir comparer', 'ouvrir style de jeu', 'ouvrir aide', 'à propos']},
  {cat:'Actions', phrases:['exporter json', 'exporter csv', 'importer sauvegarde', 'actualiser', 'mettre à jour données web', 'capturer l\'écran']},
  {cat:'Entités', phrases:['rechercher joueur <nom>', 'ouvrir joueur <nom>', 'comparer <nom> [et <nom>]']}
];
async function majWeb(){
  const btn=$('#btn-maj-web'); if(btn){btn.disabled=true; btn.textContent='MAJ...';}
  try{
    const r=await post('/api/web/mettreajour',{idApi:'tout'});
    const aj=r.ajouts||0,maj=r.misesAJour||0,lus=r.lus||0;
    const echecs=(r.sources||[]).filter(s=>!s.ok)
      .map(s=>s.source+(s.erreur?(': '+s.erreur):((s.erreurs||[]).length?(': '+s.erreurs.join(', ')):'')));
    const bilan='MAJ web : '+aj+' ajout(s), '+maj+' mise(s) à jour, '+lus+' lu(s).';
    if(echecs.length)toast(bilan+' Échec(s) — '+echecs.join(' | '),true);
    else toast(bilan);
    J=await api('/api/joueurs'); A=await api('/api/alertes');
    render();
  }catch(e){toast(e.message||'Mise à jour web impossible.',true)}
  finally{const b=$('#btn-maj-web'); if(b){b.disabled=false; b.textContent='MAJ web';}}
}
async function ouvrirStatutWeb(){
  let d;
  try{d=await api('/api/web/statut')}catch(e){toast(e.message,true);return}
  let m=$('#modal-web');
  if(!m){
    m=document.createElement('div');m.id='modal-web';m.className='modal';
    m.onclick=e=>{if(e.target===m)fermerStatutWeb()};
    document.body.append(m);
  }
  const lignes=(d.sources||[]).map(s=>{
    const last=s.dernier;
    const etat=!s.active?'<span class="badge inconnu">désactivée</span>'
      :last?(last.ok?'<span class="badge bon">OK</span>':'<span class="badge mediocre">échec</span>')
      :'<span class="badge inconnu">jamais lancée</span>';
    const erreurs=[last&&last.erreur?last.erreur:'',...(last&&last.erreurs?last.erreurs:[])].filter(Boolean).map(esc).join(' · ');
    const detail=last?`${last.lus} lus · ${last.ajoutes} ajoutés · ${last.misesAJour} maj${last.dureeMs!=null?' · '+last.dureeMs+' ms':''}${erreurs?'<br>'+erreurs:''}`:'—';
    return `<div class="style-fiche"><div style="display:flex;justify-content:space-between;gap:8px;align-items:center"><b>${esc(s.nom)}</b>${etat}</div><div class="note">${detail}</div></div>`;
  }).join('');
  m.innerHTML=`<div class="modal-card">
    <button class="x" style="float:right" onclick="fermerStatutWeb()" aria-label="Fermer">✕</button>
    <h3 style="font-size:24px;margin-bottom:6px">Sources web</h3>
    <p class="note">Dernière mise à jour : ${esc(d.derniereMaj||'jamais')}</p>
    ${lignes||'<p class="note">Aucune source configurée.</p>'}
    <div style="display:flex;gap:10px;margin-top:14px;flex-wrap:wrap">
      <button class="btn" onclick="fermerStatutWeb();majWeb()">Lancer la MAJ</button>
      <button class="btn ghost" onclick="fermerStatutWeb()">Fermer</button>
    </div>
  </div>`;
  m.classList.add('show');
}
function fermerStatutWeb(){const m=$('#modal-web');if(m)m.classList.remove('show')}
async function basculerVoix(){
  try{
    if(!etatVoix.disponible){ await chargerVoix(); }
    if(!etatVoix.disponible){ toast(etatVoix.erreur||'Commande vocale indisponible sur ce PC.',true); return; }
    const action=etatVoix.ecoute?'arreter':'demarrer';
    etatVoix=await post('/api/voix',{cle:action});
    majEtatVoix();
  }catch(e){toast(e.message||'Commande vocale impossible.',true)}
}
async function chargerVoix(){ try{etatVoix=await api('/api/voix'); majEtatVoix();}catch(e){etatVoix.erreur=e.message||'Indisponible'; majEtatVoix();} }
function majEtatVoix(){
  const b=$('#btn-voix'); if(b){ b.textContent=etatVoix.ecoute?'⏹ Voix':'🎤 Voix'; b.classList.toggle('on',!!etatVoix.ecoute); }
  const s=$('#etat-voix'); if(s){
    if(etatVoix.ecoute){ s.textContent='Voix: écoute active ('+etatVoix.culture+')'; }
    else if(etatVoix.erreur){ s.textContent='Voix: '+etatVoix.erreur; }
    else if(etatVoix.dernierTexte){ s.textContent='Dernier: '+etatVoix.dernierTexte; }
    else { s.textContent=t('version')+' '+version; }
  }
}
function ouvrirAideVoix(){
  const m=$('#aide-voix');
  if(!m){ return; }
  const liste=PHRASES_VOIX.map(c=>`<div style=\"margin:8px 0\"><b style=\"color:var(--muted)\">${esc(c.cat)}</b><div style=\"margin-left:10px;color:var(--text)\">${c.phrases.map(p=>'« '+esc(p)+' »').join(' · ')}</div></div>`).join('');
  m.innerHTML=`<div class=\"modal-card\">
    <button class=\"x\" style=\"float:right\" onclick=\"fermerAideVoix()\" aria-label=\"Fermer\">✕</button>
    <h3 style=\"font-size:26px\">Commandes vocales</h3>
    <p class=\"note\">Dites clairement une phrase parmi les exemples ci-dessous. Le matching tolère les petites erreurs de prononciation.</p>
    ${liste}
    <p class=\"note\" style=\"margin-top:12px\">Exemple : “rechercher joueur Mbappé”, “ouvrir talents”, “exporter csv”.</p>
    <button class=\"btn\" onclick=\"fermerAideVoix()\">Fermer</button>
  </div>`;
  m.classList.add('show');
}
function fermerAideVoix(){ const m=$('#aide-voix'); if(m)m.classList.remove('show'); }
function traiterCommandeVocale(msg){
  if(!msg) return;
  if(msg.etat) { etatVoix=msg.etat; majEtatVoix(); }
  if(msg.type==='commande'){
    const a=msg.action, p=(msg.parametre||'').trim();
    toast('Voix: '+(msg.texte||a));
    if(a==='ouvrir'){ if(p==='carriere'){aller('carriere');} else aller(p||'talents'); return; }
    if(a==='aide'){ ouvrirAideVoix(); return; }
    if(a==='apropos'){ apropos(); return; }
    if(a==='exporter-json'){ exporterJSON(); return; }
    if(a==='exporter-csv'){ exporterCSV(); return; }
    if(a==='importer'){ importerSauvegarde(); return; }
    if(a==='actualiser'){ location.reload(); return; }
    if(a==='maj-web'){ majWeb(); return; }
    if(a==='ocr-style'){ aller('style'); setTimeout(()=>ocrStyle(), 200); return; }
    if(a==='rechercher'){
      aller('reels');
      setTimeout(()=>{ const r=$('#rq'); if(r){r.value=p; r.form?.dispatchEvent(new Event('submit',{cancelable:true,bubbles:true}));} }, 120);
      return;
    }
    if(a==='ouvrir-joueur' || a==='comparer'){
      const noms=String(p).split('|').map(x=>x.trim()).filter(Boolean);
      const cibles=noms.map(trouverJoueurParNom).filter(Boolean);
      if(!cibles.length){ toast('Joueur introuvable: '+p,true); return; }
      if(a==='ouvrir-joueur'){ sel=cibles[0].id; aller('carriere',cibles[0].id); }
      else { for(const c of cibles){ if(!cmp.includes(c.id)) cmp.push(c.id); } cmp=cmp.slice(0,3); aller('comparer'); }
      return;
    }
  } else if(msg.type==='inconnu' || msg.type==='rejet') {
    if(msg.message) toast(msg.message, msg.type==='rejet');
    // Afficher le panneau d'aide après un rejet ou inconnu
    if(msg.type==='rejet'){ setTimeout(()=>ouvrirAideVoix(), 500); }
  } else if(msg.type==='ecoute' || msg.type==='stop') {
    if(msg.etat) etatVoix=msg.etat; majEtatVoix();
    if(msg.message) toast(msg.message);
  }
}
function normaliserNom(s){ return (s||'').normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().replace(/[^a-z0-9]+/g,' ').trim(); }
function trouverJoueurParNom(nom){
  const n=normaliserNom(nom); if(!n) return null;
  let j=J.find(x=>normaliserNom(x.nom)===n); if(j) return j;
  j=J.find(x=>normaliserNom(x.nom).includes(n) || n.includes(normaliserNom(x.nom)));
  if(j) return j;
  // score simple par tokens
  const toks=n.split(' ').filter(Boolean);
  let best=null,score=0;
  for(const cand of J){
    const cn=normaliserNom(cand.nom); let s=0;
    for(const t of toks){ if(cn.includes(t)) s+=1; }
    if(s>score){score=s; best=cand;}
  }
  return score>0 ? best : null;
}
document.addEventListener('keydown',e=>{if(e.ctrlKey&&e.shiftKey&&e.key.toLowerCase()==='o'){e.preventDefault();if(vue!=='style'){aller('style');setTimeout(()=>lancerOcr(),250);}else lancerOcr();}});
if(pont) pont.addEventListener('message',e=>{ const d=e.data; if(d && d.canal==='voix') traiterCommandeVocale(d.donnees); });
