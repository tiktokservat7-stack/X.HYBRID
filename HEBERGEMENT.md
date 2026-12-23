# X.HYBRID V1 — hébergement et mises à jour

## Ce qu'il faut héberger

Le fichier **`X.HYBRID V1.exe`** (asset de la release) suffit : c'est **un seul exe**
(~66 Mo). Il contient BouncyCastle, **le serveur privé LawinServer et le moteur
Node.js** : au premier lancement, l'app les installe elle-même dans
`%APPDATA%\FNHybrid\server` et `%APPDATA%\FNHybrid\node`. L'utilisateur n'a ni
Node.js ni dossier serveur à préparer. Il nécessite **.NET Framework 4.8**,
présent d'origine sur Windows 10 et 11.

Téléchargement : https://github.com/tiktokservat7-stack/X.HYBRID/releases/latest

L'APK Android compagnon (`dist/X.HYBRID-Mobile.apk`, ~56 Mo, Android 7.0+, ARM 32/64 bits
et x86_64) est joint à la même release sous le nom `X.HYBRID-Mobile.apk` : voir la section
« Application Android » du README (téléphone rooté nécessaire pour le mode privé).

Le site d'installation est publié avec **GitHub Pages** depuis le dossier `docs/` de la
branche `main` : <https://tiktokservat7-stack.github.io/X.HYBRID/>. Ses boutons pointent
vers `releases/latest/download/X.HYBRID.V1.exe` et
`releases/latest/download/X.HYBRID-Mobile.apk` (noms d'assets à conserver), et le script
`docs/site.js` lit la dernière release pour afficher la version et les tailles.

L'application demande l'élévation administrateur (fichier hosts + proxy SSL).
Windows SmartScreen peut afficher un avertissement sur un exe non signé :
« Informations complémentaires » → « Exécuter quand même ».

Test rapide du fichier seul (retourne 0 si le chiffrement embarqué et le contenu
serveur sont complets, 5 si le paquet embarqué manque) :

```bat
"X.HYBRID V1.exe" --self-test
"X.HYBRID V1.exe" --install-payload   :: installe le serveur, compte rendu dans %TEMP%\xhybrid-payload.txt
```

## Dépôt GitHub utilisé

Par défaut : **`tiktokservat7-stack/X.HYBRID`**
(https://github.com/tiktokservat7-stack/X.HYBRID). Pour un autre dépôt, deux solutions sans
recompiler :

1. déposer à côté de l'exe un fichier `updates.txt` contenant une seule ligne,
   par exemple `mon-compte/mon-repo` (ou l'URL complète du dépôt) ;
2. ou définir la variable d'environnement `XHYBRID_UPDATE_REPO`.

Sinon, modifier `DefaultRepo` dans
[UpdateService.cs](FNHybridLauncher/UpdateService.cs) avant de compiler.

## Publier une version (exemple V1.3)

1. Dans [AppInfo.cs](FNHybridLauncher/AppInfo.cs), incrémenter :
   - `Version = "1.3"` (affiché « V1.3 »)
   - `VersionTag = "v1.3.0"` (comparé aux tags GitHub)
2. Regénérer le contenu embarqué (obligatoire après toute modification du serveur
   ou de son dossier) :

   ```bat
   powershell -ExecutionPolicy Bypass -File tools\make-payload.ps1
   ```

   Si le serveur embarqué change, incrémenter aussi `ServerPayload.Version` dans
   [ServerPayload.cs](FNHybridLauncher/ServerPayload.cs) : les installations qui
   ont déjà le serveur le mettent alors à jour (profils et config conservés).
3. Compiler :

   ```bat
   cd FNHybridLauncher
   dotnet build FNHybridLauncher.csproj -c Release -o bin/staging
   ```

4. Sur GitHub : **Releases → Draft a new release**
   - tag : `v1.3.0` (doit être **supérieur** au tag de la version installée) ;
   - joindre l'exe sous le nom **`X.HYBRID.V1.exe`** (sans espace, pour que le lien
     `releases/latest/download/X.HYBRID.V1.exe` du site reste valable). N'importe quel
     fichier `.exe` fonctionne pour la mise à jour ; ceux contenant « x.hybrid » dans
     le nom sont préférés ;
   - joindre l'APK Android sous le nom **`X.HYBRID-Mobile.apk`** ;
   - joindre aussi **`dist/serveur-source.zip`** : l'exe distribue du code
     GPL-3.0 (LawinServer), la release doit donc proposer ses sources ;
   - publier la release (pas en brouillon).

Au lancement suivant, l'application interroge
`https://api.github.com/repos/<dépôt>/releases/latest` :

1. fenêtre « Mise à jour disponible » avec les notes de la release
   (« Installer maintenant » / « Plus tard ») ;
2. téléchargement avec barre de progression ;
3. fermeture, remplacement de l'exe, redémarrage automatique ;
4. suppression de l'ancienne version (`X.HYBRID V1.exe.old`) par le script.

La vérification est silencieuse si le dépôt n'existe pas, si Internet est coupé
ou si la version est à jour. Aucune fenêtre ne s'ouvre pendant une partie ou
pendant une connexion Epic.

## Session conservée

Les comptes, jetons DPAPI et préférences sont dans :

```
%APPDATA%\FNHybrid\
```

La mise à jour ne touche jamais ce dossier : après redémarrage, la session Epic
est restaurée comme avant.

## Sécurité

- Le dépôt doit être **public** (l'API GitHub est lue sans jeton).
- Toute personne ayant le droit de publier une release sur ce dépôt peut
  distribuer un exe : active la double authentification et limite les
  collaborateurs.
- L'exe téléchargé est vérifié comme exécutable Windows (en-tête MZ, taille
  minimale) mais **n'est pas signé**. Si tu veux empêcher toute substitution,
  signe les exes (certificat de signature de code) et vérifie la signature
  avant publication.
- Ne mets jamais de jeton GitHub dans l'exe : il serait lisible par tous.

## Rappel des fichiers

- `FNHybridLauncher/AppInfo.cs` — nom, version affichée, tag comparé.
- `FNHybridLauncher/UpdateService.cs` — dépôt, vérification, téléchargement,
  script de remplacement.
- `FNHybridLauncher/UpdateWindow.cs` — fenêtre de proposition/progression.
- `FNHybridLauncher/ServerPayload.cs` — installation du serveur embarqué dans
  `%APPDATA%\FNHybrid` (version du paquet, données du joueur préservées).
- `tools/make-payload.ps1` — fabrique `payload.zip` (serveur + Node) et
  `dist/serveur-source.zip`.
- `dist/X.HYBRID V1.exe` — fichier produit en local, joint à la release GitHub (`X.HYBRID.V1.exe`).
- `dist/X.HYBRID-Mobile.apk` — application Android compagnon, jointe à la release (`X.HYBRID-Mobile.apk`).
- `dist/serveur-source.zip` — sources du serveur embarqué (GPL-3.0), joint à la release.
- `docs/` — site d'installation statique publié par GitHub Pages (`index.html`, `site.css`, `site.js`, `icon.png`, captures).
