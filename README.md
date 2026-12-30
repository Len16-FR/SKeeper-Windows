# SKeeper

Outil de capture d'écran léger, rapide et local pour Windows.

- Un seul exécutable, sans installateur ni dépendance externe (.NET Framework 4.x, inclus dans Windows 10/11).
- Capture de zone libre au glisser, capture intelligente au clic (détection de fenêtre ou de contrôle/zone interne sous le curseur) et capture plein écran (ou 2e appui sur le raccourci de capture).
- Plein écran sur tous les écrans ou sur l'écran actif seul (celui sous la souris), au choix depuis le menu de l'icône.
- Capture différée (3, 5 ou 10 s) pour capturer un menu ou une infobulle ouverts ; compte à rebours dans l'infobulle de l'icône, le raccourci de capture déclenche tout de suite.
- Raccourci **Refaire la dernière zone** (`Ctrl+Shift+R` par défaut) et mini-éditeur intégré (flèche, ligne, cadre, ellipse, surligneur, flouter, numérotation d'étapes, **texte**, **recadrage**, **redimensionnement**, copie ou enregistrement PNG).
- Galerie récente accessible par raccourci ou clic gauche sur l'icône de notification : jusqu'à 5000 captures affichées sans ralentir (miniatures mises en cache sur disque), glisser-déposer, copie vers le presse-papiers (image + fichier, pour coller aussi dans l'Explorateur et sur le Bureau).
- Option dédiée pour utiliser **Impr. écran** pour capturer, avec détection et proposition de désactivation de `PrintScreenKeyForSnippingEnabled` dans le registre Windows si Windows intercepte la touche.
- Conservation configurable : **illimitée par défaut**. Si vous fixez une limite (nombre de captures ou durée), seuls les fichiers `capture_*.png` sont concernés et ils partent à la **corbeille** Windows (récupérables).

---

## Compilation

Aucun outil tiers à installer : Windows fournit le compilateur C# du .NET Framework.

```bat
build.cmd
```

L'exécutable généré est `bin\SKeeper.exe`. `build.cmd` utilise `assets\SKeeper.ico` (icône du `.exe` et des fenêtres) et `assets\app.manifest` (DPI, version de Windows) ; si l'un d'eux manque, la compilation continue avec un avertissement.

Le code reste volontairement compatible avec le compilateur C# 5 livré avec Windows (`csc.exe` du .NET Framework 4.x) : pas de `?.`, de `$""` ni de `nameof`.

---

## Utilisation

### Capture d'écran (`Ctrl+Alt+P` ou `Impr. écran` selon configuration)
1. Déclenchez la capture (`Ctrl+Alt+P` par défaut, ou `Impr. écran` si l'option dédiée est activée) : l'écran est figé et assombri.
2. Choisissez votre mode :
   - **Glisser** : trace une zone rectangulaire libre.
   - **Clic** : capture la zone/contrôle interne survolé (en orange) ou la fenêtre complète (en vert, notamment sur la barre de titre ou les boutons système).
   - **2e appui sur le raccourci de capture** : déclenche immédiatement une capture plein écran.
   - **Clic droit** ou **Échap** : annule la capture.

| Action | Raccourci / Geste par défaut |
|---|---|
| Capturer (zone / fenêtre / 2e appui plein écran) | `Ctrl+Alt+P` (ou `Impr. écran` si activé) |
| Refaire la dernière zone capturée | `Ctrl+Shift+R` |
| Ouvrir / fermer la galerie | `Ctrl+Shift+G` ou clic gauche sur l'icône |
| Annuler une capture | `Échap` ou clic droit |

Maintenir un raccourci enfoncé ne déclenche qu'une seule capture. Si un raccourci est déjà utilisé par un autre programme, SKeeper l'indique dans une notification (un clic dessus ouvre les paramètres).

Après une capture, une notification propose d'ouvrir l'éditeur en un clic. Si l'enregistrement échoue (disque plein, dossier inaccessible), la capture est tout de même copiée dans le presse-papiers et la notification le dit.

### Galerie des captures
Ouvrable via **`Ctrl+Shift+G`** ou **clic gauche** sur l'icône SKeeper dans la zone de notification :

- **Boutons en haut** : `Zone`, `Refaire zone`, `Plein écran`, `Dossier`, `↻` (actualiser, `F5` au clavier).
- **Survol** : laissez le curseur 1 seconde sur une capture pour en voir un aperçu agrandi, avec son nom et sa taille. Il disparaît dès que le curseur quitte la capture.
- **Sélection multiple** : `Ctrl+clic` ajoute ou retire une capture, `Maj+clic` en prend plusieurs à la suite, `Ctrl+A` prend tout ; on peut aussi tracer un cadre à la souris. Les captures sélectionnées sont en bleu avec une pastille cochée.
- **Double-clic** : ouvre la capture dans le mini-éditeur.
- **`Entrée` ou `Ctrl+C`** : copie la capture dans le presse-papiers (image + fichier). Avec plusieurs captures sélectionnées, ce sont les fichiers qui sont copiés, de la plus ancienne à la plus récente : ils se collent dans l'Explorateur ou dans les applications qui acceptent des fichiers, mais pas dans Paint, car le presse-papiers ne peut contenir qu'une image.
- **Glisser-déposer** : glisse l'image/le fichier (ou toute la sélection) vers une application ou un dossier. Le glisser-déposer ne touche pas au presse-papiers : ce que vous aviez copié avant reste en place.
- **Clic droit** : copier, modifier, afficher dans l'Explorateur ou supprimer (`Suppr`). La suppression demande confirmation et envoie la capture à la **corbeille** (sauf sur un lecteur réseau ou amovible, où elle est définitive et signalée comme telle).
- Seuls les fichiers `capture_*.png` sont affichés ; les autres fichiers du dossier sont ignorés.

La galerie affiche les captures les plus récentes, jusqu'à **5000** (réglable), chacune avec sa miniature et sa date et heure de capture (lues dans le nom du fichier ; le nom complet apparaît dans l'aperçu). Elle est « virtuelle » : seules les cellules visibles sont dessinées et environ 300 miniatures sont gardées en mémoire, donc l'ouverture reste rapide même avec des milliers de captures.

### Mini-éditeur
Peut s'ouvrir automatiquement après une capture, en cliquant sur la notification, ou depuis la galerie :

- **Outils** : Flèche, Ligne, Cadre, Ellipse, Surligner, Flouter, Numéro, Texte, Recadrer.
- **Couleurs** : rouge, orange, jaune, vert, bleu. **Taille** (S / M / L) : épaisseur des traits et hauteur du texte.
- **Texte** : cliquez sur l'image et tapez directement ; `Entrée` valide, `Maj+Entrée` va à la ligne, `Échap` abandonne. Un clic ailleurs sur l'image valide aussi. Le texte est cerné d'un liseré contrasté pour rester lisible sur tout fond ; il suit le recadrage et le redimensionnement.
- **Recadrer** : choisissez l'outil, tracez la zone à garder (le reste est assombri, sa taille s'affiche), puis `Entrée` ou double-clic dans la zone pour valider ; `Échap` abandonne. Les annotations suivent l'image ; celles qui sortent entièrement de la zone disparaissent. Un simple clic ne déplace pas la zone : retracez-la si besoin.
- **Redimensionner…** : choisissez un pourcentage ou une taille en pixels (proportions conservées par défaut ; maximum 16 384 px de côté et 64 millions de pixels). Les annotations suivent l'échelle mais gardent l'épaisseur de leurs traits : pour un résultat net, redimensionnez de préférence avant d'annoter.
- **`Ctrl+Z` / Annuler** : annule la dernière annotation, le dernier recadrage ou le dernier redimensionnement (les 8 dernières modifications d'image sont mémorisées). Une zone de recadrage non validée est abandonnée en premier.
- **`Ctrl+C`** : copier l'image modifiée dans le presse-papiers (avec fichier PNG temporaire joint pour collage).
- **`Ctrl+S` / Enregistrer** : remplace le fichier d'origine par l'image modifiée (annotations, recadrage, redimensionnement ; elle est aussi copiée dans le presse-papiers). La première fois dans une session, SKeeper demande confirmation et propose à la place **Copie PNG**, qui crée un nouveau fichier sans toucher à l'original.
- **Fermeture** (`Échap`, croix) avec des modifications non enregistrées : SKeeper demande d'enregistrer une copie, de fermer sans enregistrer, ou de revenir à l'éditeur.

### Menu de la zone de notification
Clic droit sur l'icône SKeeper :
- **Capturer**, **Refaire la dernière zone**, **Ouvrir la galerie des captures**, **Ouvrir le dossier des captures**.
- **Démarrer avec Windows** : option à activer manuellement (non activée par défaut).
- **Paramètres…**, **À propos de SKeeper…**, **Quitter**.

---

## Paramètres

Clic droit sur l'icône > **Paramètres…**. Les modifications s'appliquent dès la validation par **OK** ; **Annuler** ne change rien (y compris dans le registre).

| Réglage | Description |
|---|---|
| Dossier d'enregistrement automatique | Dossier de destination des captures PNG (`%USERPROFILE%\Pictures\SKeeper` par défaut). Vérifié (création et écriture) avant d'être accepté |
| Copier immédiatement dans le presse-papiers | Copie l'image (et le fichier PNG) après chaque capture |
| Ouvrir automatiquement le mini-éditeur | Ouvre l'éditeur dès la capture terminée |
| Détecter les zones / contrôles internes | Active la détection des zones enfants hors barre de titre / boutons système |
| Démarrer avec Windows | Ajoute ou supprime l'entrée `SKeeper` dans `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` uniquement sur action explicite |
| Nombre max de captures gardées | `0` = illimité (par défaut), sinon `1..100000`. Au-delà, les plus anciennes `capture_*.png` partent à la corbeille |
| Durée de conservation (jours) | `0` = illimitée (par défaut), sinon `1..3650`. Les `capture_*.png` plus vieilles partent à la corbeille |
| Captures affichées dans la galerie | `1..5000` (`5000` par défaut). N'efface rien : limite seulement l'affichage |
| Déclenchement et raccourcis clavier globaux | Option dédiée **Impr. écran** (grise le raccourci clavier Capturer) ou saisie directe (`Ctrl`, `Alt`, `Shift` ou `Win` + touche ; `Retour arrière` / `Suppr` pour effacer) |

**Conservation.** Quand vous validez une règle nouvelle ou plus stricte, SKeeper indique d'abord combien de captures partiraient à la corbeille et demande confirmation. Ensuite, la règle est appliquée au démarrage et après chaque capture, en arrière-plan. Seuls les fichiers nommés `capture_AAAA-MM-JJ_HH-MM-SS.png` (avec éventuellement un suffixe `_n`) sont concernés : tout autre fichier placé dans le dossier n'est jamais touché. Sur un lecteur réseau ou amovible (clé USB), qui n'a pas de corbeille Windows, ou si la corbeille est désactivée pour le lecteur, la suppression est définitive : SKeeper le précise avant de demander confirmation.

**Impr. écran.** Le réglage Windows (`PrintScreenKeyForSnippingEnabled`) n'est modifié qu'à la validation par **OK**, après votre accord. Si Impr. écran ouvre encore l'outil de capture de Windows ensuite, fermez puis rouvrez votre session.

### Fichier de configuration
`%LOCALAPPDATA%\SKeeper\SKeeper.ini` (texte, une clé par ligne). Clés de conservation : `MaxKeptFiles` (`0` = illimité), `RetentionDays` (`0` = illimitée), `GalleryMaxItems`. Une ancienne clé `MaxGalleryItems` (présente dans les versions de développement précédentes) est ignorée volontairement : elle valait `60` par défaut et servait aussi à la purge, la reprendre supprimerait des captures que vous n'avez jamais demandé de supprimer.

---

## Comportement local & Confidentialité

| Aspect | Détail |
|---|---|
| Stockage | Captures PNG dans le dossier choisi ; configuration dans `%LOCALAPPDATA%\SKeeper\SKeeper.ini` ; fichiers temporaires dans `%TEMP%\SKeeper` (purgés au-delà d'un jour) |
| Cache de miniatures | Sous-dossier masqué `.thumbs` du dossier de captures (une petite image (de quelques Ko à quelques dizaines de Ko) par capture, créée à la demande). Peut être supprimé à tout moment : il est reconstruit tout seul |
| Journal d'erreurs | `%LOCALAPPDATA%\SKeeper\SKeeper.log` : erreurs techniques uniquement (jamais d'image), limité à environ 256 Ko, jamais envoyé nulle part |
| Réseau | Aucun accès réseau, aucune télémétrie, aucune élévation de privilèges |
| Démarrage automatique | Désactivé par défaut ; modifié uniquement lorsque vous cochez/décochez **Démarrer avec Windows** |
| Touche Impr. écran | Si l'option dédiée est activée et que Windows a réactivé `PrintScreenKeyForSnippingEnabled` (ou `PrintScreenKeyForSnipping`) dans `HKCU\Control Panel\Keyboard`, SKeeper propose de le passer à `0` (au démarrage, et à la validation des paramètres) |
| Raccourcis globaux | Enregistrés via l'API Win32 `RegisterHotKey` (pas de hook clavier global permanent) |
| Conservation | Illimitée par défaut. Si activée : seules les `capture_*.png` sont retirées, vers la corbeille |

---

## En cas de problème

- **Un raccourci ne répond pas** : une autre application l'utilise sans doute. SKeeper le signale au démarrage ou à la validation des paramètres ; modifiez-le dans **Paramètres…**.
- **Impr. écran ouvre l'outil Windows** : acceptez de passer `PrintScreenKeyForSnippingEnabled` à `0` quand SKeeper le propose, puis fermez et rouvrez votre session si nécessaire.
- **Une erreur s'est produite** : consultez `%LOCALAPPDATA%\SKeeper\SKeeper.log` (accessible aussi depuis **À propos de SKeeper…** > dossier de configuration).
- **La galerie semble en retard** : `↻` (ou `F5`) force la relecture du dossier.

---

## Architecture

```text
assets/
  SKeeper.ico       icône de l'exécutable et des fenêtres (embarquée par build.cmd)
  app.manifest      niveau d'exécution, DPI par écran, versions de Windows supportées
src/
  Program.cs        point d'entrée, DPI awareness, instance unique (Mutex), erreurs inattendues
  TrayApp.cs        icône de notification, raccourcis globaux, flux de capture, menu, notifications, rétention en arrière-plan
  OverlayForm.cs    superposition plein écran figé, sélection libre, détection fenêtre/zone
  ScreenCapture.cs  capture d'écran, sauvegarde PNG atomique, chargement d'image, copie presse-papiers (WinForms + DIB + FileDrop)
  EditorForm.cs     mini-éditeur (annotations, recadrage, redimensionnement, historique d'annulation)
  ResizeForm.cs     fenêtre « Redimensionner l'image » (pourcentage ou pixels)
  GalleryForm.cs    galerie virtuelle des captures récentes, sélection multiple, miniatures chargées en arrière-plan, glisser-déposer
  PreviewForm.cs    aperçu agrandi affiché au survol d'une capture dans la galerie
  ThumbnailCache.cs cache disque des miniatures (.thumbs) : création, lecture, nettoyage
  BitmapLru.cs      cache mémoire des miniatures affichées (mémoire bornée)
  Settings.cs       configuration `.ini`, liste des captures, règles de conservation, démarrage Windows, registre Impr. écran
  SettingsForm.cs   fenêtre des paramètres, validation, saisie directe des raccourcis
  FileOps.cs        envoi à la corbeille (shell Windows), ouverture de dossiers
  ErrorLog.cs       journal d'erreurs local
  AboutForm.cs      fenêtre « À propos de SKeeper »
  AppIcon.cs        chargement des icônes (fenêtres, notification, à propos)
  AssemblyInfo.cs   version et informations de l'assembly (source unique du numéro de version)
  Native.cs         appels Win32 / DWM (`RegisterHotKey`, `EnumWindows`, `DwmGetWindowAttribute`, etc.)
```

---

## Historique

- **1.3.0** : dans la galerie, **aperçu agrandi** après 1 seconde de survol et **sélection multiple** (copier, glisser ou supprimer plusieurs captures d'un coup) ; les captures non sélectionnées n'apparaissent plus en bleu.
- **1.2.0** : **capture différée** (3, 5 ou 10 s) et **plein écran limité à l'écran actif** (au choix depuis le menu de l'icône) ; l'éditeur gagne les outils **Texte**, **Ligne** et **Ellipse** et un réglage de **taille** (S / M / L) ; la saisie des raccourcis n'interroge plus le clavier globalement (retrait de `GetAsyncKeyState`).
- **1.1.0** : l'éditeur gagne le **recadrage** et le **redimensionnement** (annulables avec `Ctrl+Z`) ; sa barre d'outils passe à la ligne quand la fenêtre est étroite au lieu de couper des boutons.
- **1.0.0** : première version publique. Capture de zone, de fenêtre ou de contrôle, et plein écran ; mini-éditeur d'annotations ; galerie jusqu'à 5000 captures avec cache de miniatures ; copie dans le presse-papiers (image et fichier) ; conservation configurable (illimitée par défaut, corbeille Windows) ; raccourcis clavier configurables ; journal d'erreurs.

---

## Développement & Licence

L'exécutable compilé localement n'est pas signé numériquement : un filtre ou antivirus peut demander confirmation lors des premiers tests, et vous pouvez inspecter ou compiler l'ensemble des sources vous-même via `build.cmd`.

Projet développé avec l'assistance d'une IA et testé localement.

Distribué sous licence [MIT](LICENSE).
