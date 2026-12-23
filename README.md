# X.HYBRID V1

Launcher Fortnite pour serveur privé (LawinServer), interface noir / bleu électrique,
session Epic persistante et **mises à jour automatiques** depuis les releases de ce dépôt.

🌐 **Site d'installation (PC et Android) : <https://tiktokservat7-stack.github.io/X.HYBRID/>**

![Accueil X.HYBRID V1](docs/home.png)

## Télécharger

- **Site d'installation** : <https://tiktokservat7-stack.github.io/X.HYBRID/>
- [**Dernière release**](https://github.com/tiktokservat7-stack/X.HYBRID/releases/latest) :
  `X.HYBRID.V1.exe` (PC) et `X.HYBRID-Mobile.apk` (Android, voir plus bas).

- **Un seul fichier** : aucune DLL à côté, et **rien d'autre à installer** — le serveur
  privé et le moteur Node.js sont embarqués dans l'exe et s'installent tout seuls au
  premier lancement (`%APPDATA%\FNHybrid\server` et `%APPDATA%\FNHybrid\node`).
- Nécessite **.NET Framework 4.8** (présent sur Windows 10/11). Node.js n'est **pas**
  nécessaire : sa version embarquée est utilisée.
- L'application demande l'élévation administrateur (fichier `hosts` + proxy SSL).
- Exe non signé : SmartScreen peut demander « Informations complémentaires » →
  « Exécuter quand même ».

Au lancement, le launcher vérifie les releases GitHub. Si une version plus récente
existe, il propose de l'installer, affiche la progression, se ferme, remplace son exe,
redémarre la nouvelle version et supprime l'ancienne. **La session Epic est conservée.**

![Mise à jour](docs/update.png)

## Fonctionnalités

- Demande de connexion au démarrage quand aucune session n'est enregistrée.
- Connexion Epic par code d'activation (aucun mot de passe stocké).
- Jetons de session chiffrés avec DPAPI, restauration automatique au démarrage.
- Lancement de Fortnite via Epic Games Launcher, en ligne ou en mode privé.
- Proxy SSL local + redirection `hosts` vers LawinServer.
- Profil du serveur privé : V-Bucks, niveau, pseudo.
- Console intégrée, notifications Windows.
- Un seul exe, mises à jour GitHub.

## Application Android (X.HYBRID Mobile)

`X.HYBRID-Mobile.apk` (joint à la release, construit dans `dist/`) est l'application
compagnon pour Android (sources dans `XHybridMobile/`). Elle ne contient pas Fortnite :
le jeu doit être installé sur le téléphone. Un seul APK pour tous les téléphones :
Android 7.0 et plus, processeurs ARM 64 bits (`arm64-v8a`), ARM 32 bits (`armeabi-v7a`)
et x86_64 (émulateurs). Avec le PC allumé et X.HYBRID lancé sur le même Wi-Fi :

1. **Serveur privé** : dans l'app, indique l'IP du PC (affichée par le launcher) puis
   « Tester ». L'app lit `http://<PC>:8082/xhybrid/status`.
2. **Certificat** : « Télécharger le certificat » récupère `http://<PC>:8082/xhybrid/ca.cer`.
   Le bouton normal l'ajoute au magasin utilisateur (pas assez pour Fortnite) ; le bouton
   root l'installe dans le magasin système (obligatoire pour le mode privé).
3. **Mode privé** : active le VPN local X.HYBRID. Seul le DNS de Fortnite passe dedans :
   les domaines du jeu (`fngw`, `fortnitecontent`, `fortnite-public-service`,
   `matchmaker`…) reçoivent l'IP du PC, le reste garde le vrai DNS. Aucun root n'est
   nécessaire pour ce VPN.
4. **Lancer Fortnite** ouvre le jeu. Le PC termine le TLS avec son certificat FNHybrid CA
   et répond comme le proxy PC (mêmes règles : pages du salon, boutique, relais
   matchmaking, lobby uniquement côté privé).

Côté PC, quand le proxy X.HYBRID démarre, la passerelle mobile écoute sur les adresses
IPv4 privées du PC : `https://<PC>:443` (TLS transparent, certificat choisi par SNI) et
`http://<PC>:8082` (état + certificat CA). Elle ajoute une règle de pare-feu Windows
« X.HYBRID Mobile » (profils privé, domaine et public). Si le port 443 est déjà pris, elle l'écrit
dans le journal et le proxy PC continue de marcher.

**Limite importante :** comme la plupart des apps Android récentes, Fortnite mobile
refuse les certificats ajoutés par l'utilisateur. Le mode privé ne marche donc que sur
un téléphone **rooté** (Magisk), avec le certificat dans le magasin système (bouton
« Installer en certificat système (root) » de l'app). Sans root, le lobby avec tous les
skins reste sur PC. L'APK est signé avec la clé de développement Android (pas de clé de
publication). Aucun test sur un vrai téléphone n'a été fait ici.

Compiler l'APK (outils Android hors dépôt, dans `tools/android-build/`) :

```bat
bash tools/android-build/setup.sh
cd XHybridMobile
set JAVA_HOME=%CD%\..\tools\android-build\jdk17
set ANDROID_HOME=%CD%\..\tools\android-build\sdk
set ANDROID_SDK_ROOT=%ANDROID_HOME%
dotnet build XHybridMobile.csproj -c Release
copy bin\Release\net9.0-android\com.xhybrid.mobile-Signed.apk ..\dist\X.HYBRID-Mobile.apk
```

L'APK produit (~56 Mo) contient les trois architectures (`arm64-v8a`, `armeabi-v7a`,
`x86_64`) : ne pas remettre `RuntimeIdentifiers` sur `android-arm64` seul, sinon les
téléphones 32 bits refusent l'installation (« application non compatible »).

## Compiler

Le contenu embarqué (serveur + moteur Node.js) se fabrique d'abord :

```bat
powershell -ExecutionPolicy Bypass -File tools\make-payload.ps1
cd FNHybridLauncher
dotnet build FNHybridLauncher.csproj -c Release -o bin/staging
```

`make-payload.ps1` produit `FNHybridLauncher/payload.zip` (embarqué dans l'exe) et
`dist/serveur-source.zip` (sources du serveur, à joindre aux releases). Le fichier
produit est `X.HYBRID V1.exe` (~66 Mo). Contrôles rapides :

```bat
"X.HYBRID V1.exe" --self-test          :: chiffrement + contenu embarqué (0 = OK)
"X.HYBRID V1.exe" --install-payload    :: installe le serveur sans ouvrir la fenêtre
```

## Données locales

```
%APPDATA%\FNHybrid\        comptes, préférences, journaux
%APPDATA%\FNHybrid\server\ serveur privé installé automatiquement
%APPDATA%\FNHybrid\node\   moteur Node.js embarqué
```

Aucun jeton n'est écrit dans le dépôt ni dans le dossier de l'application.
La variable d'environnement `XHYBRID_HOME` permet de déplacer tout ce dossier
(profil séparé, utilisé par les tests).

## Serveur privé

Le serveur est [LawinServer](https://github.com/Lawin0129/LawinServer) (GPLv3),
adapté pour X.HYBRID et **embarqué dans l'exe** : au premier besoin, il est
extrait dans `%APPDATA%\FNHybrid\server` avec le moteur Node.js. Les profils, la
configuration et les données du joueur ne sont jamais écrasés lors d'une mise à
jour. Un dossier `LawinServer` placé à côté du launcher reste utilisé en priorité
(pratique pour développer le serveur).

## Mises à jour

Voir [HEBERGEMENT.md](HEBERGEMENT.md) : dépôt, tags, release, sécurité.

## Avertissement

Projet communautaire non affilié à Epic Games. Utilise ton propre compte et ton
propre serveur. Les marques citées appartiennent à leurs propriétaires.
