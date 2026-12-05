using ScoutLink.Ui;

/// <summary>
/// Page web mobile du compagnon : HTML/CSS/JS inline, sans ressource externe. Le CSP du serveur n'autorise
/// que ce script et cette feuille de style (nonce par réponse) ; tout texte reçu est affiché via textContent.
/// </summary>
public static class PageMobile
{
    public static string Html(string nonce, string urlEnvoi, int tailleMaxMo)
    {
        string html = Modele;
        // Textes d'interface (clés = texte français exact du modèle) : traduits selon la langue de l'application.
        foreach (string fr in Textes)
            html = html.Replace(fr, L.T(fr), StringComparison.Ordinal);
        return html
            .Replace("{{LANG}}", L.Code, StringComparison.Ordinal)
            .Replace("{{NONCE}}", nonce, StringComparison.Ordinal)
            .Replace("{{UPLOAD}}", urlEnvoi, StringComparison.Ordinal)
            .Replace("{{MAXMO}}", tailleMaxMo.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{{TROP}}", L.F("Photo trop volumineuse ({0} Mo maximum).", tailleMaxMo), StringComparison.Ordinal);
    }

    private static readonly string[] Textes =
    {
        L.T("ScoutLink - Compagnon mobile"),
        L.T("Photographiez l'écran de statistiques de fin de match : la photo est envoyée à votre PC, qui lit les stats."),
        L.T("Aperçu de la photo"),
        L.T("Prendre une photo"),
        L.T("Envoyer au PC"),
        L.T("Cadrez tout le tableau de stats, sans reflet, puis validez la photo."),
        L.T("Envoyer une autre photo"),
        L.T("Reprendre la photo"),
        L.T("Vérifiez que les chiffres sont lisibles, puis envoyez."),
        L.T("Envoi en cours..."),
        L.T("Analyse par le PC..."),
        L.T("Erreur"),
        L.T("Réponse inattendue du PC (code {0})."),
        L.T("Stats reconnues - confiance {0} %"),
        L.T("Session enregistrée sur le PC."),
        L.T("A valider sur le PC (ScoutLink, Mode jeu)."),
        L.T("Photo non exploitable"),
        L.T("Connexion perdue"),
        L.T("Vérifiez que le téléphone est sur le même Wi-Fi que le PC et que le compagnon est toujours démarré."),
    };

    private const string Modele = """
<!DOCTYPE html>
<html lang="{{LANG}}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="referrer" content="no-referrer">
<title>ScoutLink - Compagnon mobile</title>
<style nonce="{{NONCE}}">
:root{color-scheme:dark light;--fond:#0f1720;--carte:#18232f;--texte:#e8eef4;--texte2:#9fb0c0;--accent:#3ddc84;--danger:#ff6b6b}
@media (prefers-color-scheme:light){:root{--fond:#f2f5f8;--carte:#fff;--texte:#14202b;--texte2:#566676;--accent:#0a8f4d;--danger:#c62828}}
*{box-sizing:border-box}
body{margin:0;font-family:system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;background:var(--fond);color:var(--texte);padding:16px;max-width:560px;margin-inline:auto}
h1{font-size:1.3rem;margin:4px 0 2px}
p{color:var(--texte2);line-height:1.45;margin:6px 0}
.carte{background:var(--carte);border-radius:14px;padding:16px;margin-top:14px}
.btn{display:block;width:100%;padding:16px;border:0;border-radius:12px;font-size:1.05rem;font-weight:600;text-align:center;background:var(--accent);color:#04210f;cursor:pointer}
.btn.sec{background:transparent;color:var(--texte);border:1px solid var(--texte2)}
.btn[disabled]{opacity:.5}
input[type=file]{position:absolute;width:1px;height:1px;opacity:0;pointer-events:none}
#apercu{display:none;width:100%;max-height:50vh;object-fit:contain;border-radius:10px;margin-bottom:12px;background:#000}
progress{width:100%;height:14px;margin-top:12px;display:none}
#resultat{display:none}
#resultat.ok{border-left:4px solid var(--accent)}
#resultat.ko{border-left:4px solid var(--danger)}
#statut{font-weight:600}
ul{padding-left:18px;margin:8px 0;columns:2}
li{margin:2px 0}
.cache{display:none}
</style>
</head>
<body>
<h1>ScoutLink - Compagnon mobile</h1>
<p>Photographiez l'écran de statistiques de fin de match : la photo est envoyée à votre PC, qui lit les stats.</p>
<div class="carte">
<img id="apercu" alt="Aperçu de la photo">
<label class="btn" id="choisir" for="photo">Prendre une photo</label>
<input type="file" id="photo" accept="image/*" capture="environment">
<button class="btn cache" id="envoyer" type="button">Envoyer au PC</button>
<progress id="progression" max="100" value="0"></progress>
<p id="info">Cadrez tout le tableau de stats, sans reflet, puis validez la photo.</p>
</div>
<div class="carte" id="resultat" aria-live="polite">
<div id="statut"></div>
<p id="message"></p>
<ul id="stats"></ul>
<button class="btn sec cache" id="autre" type="button">Envoyer une autre photo</button>
</div>
<script nonce="{{NONCE}}">
(function(){
"use strict";
var MAX={{MAXMO}}*1024*1024;
var $=function(i){return document.getElementById(i)};
var photo=$("photo"),apercu=$("apercu"),envoyer=$("envoyer"),choisir=$("choisir"),prog=$("progression"),info=$("info"),res=$("resultat"),autre=$("autre");
var fichier=null,url=null,enCours=false;
function raz(){
  if(url){URL.revokeObjectURL(url);url=null}
  fichier=null;photo.value="";apercu.style.display="none";envoyer.className="btn cache";envoyer.disabled=false;
  choisir.className="btn";choisir.textContent="Prendre une photo";prog.style.display="none";prog.value=0;
  info.textContent="Cadrez tout le tableau de stats, sans reflet, puis validez la photo.";
}
photo.addEventListener("change",function(){
  var f=photo.files&&photo.files[0];
  if(!f)return;
  res.style.display="none";
  if(f.size>MAX){raz();info.textContent="{{TROP}}";return}
  fichier=f;
  if(url)URL.revokeObjectURL(url);
  url=URL.createObjectURL(f);apercu.src=url;apercu.style.display="block";
  envoyer.className="btn";choisir.className="btn sec";choisir.textContent="Reprendre la photo";
  info.textContent="Vérifiez que les chiffres sont lisibles, puis envoyez.";
});
function afficher(ok,statut,message,stats){
  res.style.display="block";res.className="carte "+(ok?"ok":"ko");
  $("statut").textContent=statut;$("message").textContent=message||"";
  var ul=$("stats");ul.textContent="";
  (stats||[]).forEach(function(s){var li=document.createElement("li");li.textContent=s.nom+" : "+s.valeur;ul.appendChild(li)});
  autre.className="btn sec";
}
envoyer.addEventListener("click",function(){
  if(!fichier||enCours)return;
  enCours=true;envoyer.disabled=true;prog.style.display="block";prog.value=0;info.textContent="Envoi en cours...";
  var x=new XMLHttpRequest();
  x.open("POST","{{UPLOAD}}");
  x.setRequestHeader("Content-Type",fichier.type||"application/octet-stream");
  x.upload.onprogress=function(e){if(e.lengthComputable){prog.value=Math.round(e.loaded*100/e.total);if(e.loaded>=e.total)info.textContent="Analyse par le PC..."}};
  x.onload=function(){
    enCours=false;var r=null;
    try{r=JSON.parse(x.responseText)}catch(e){}
    if(!r){afficher(false,"Erreur","Réponse inattendue du PC (code {0}).".replace("{0}",x.status));raz();return}
    if(r.ok){
      afficher(true,"Stats reconnues - confiance {0} %".replace("{0}",r.confiance),(r.resume||"")+(r.enregistree?" Session enregistrée sur le PC.":" A valider sur le PC (ScoutLink, Mode jeu)."),r.stats);
    }else{afficher(false,"Photo non exploitable",r.message)}
    raz();
  };
  x.onerror=function(){enCours=false;afficher(false,"Connexion perdue","Vérifiez que le téléphone est sur le même Wi-Fi que le PC et que le compagnon est toujours démarré.");raz()};
  x.ontimeout=x.onerror;x.timeout=180000;
  x.send(fichier);
});
autre.addEventListener("click",function(){res.style.display="none";raz();photo.click()});
})();
</script>
</body>
</html>
""";
}
