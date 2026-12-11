# Notes de version

Toutes les évolutions de Windows4Windows, version par version.
Numérotation **Vx.y.z** : x = version majeure, y = nouvelles fonctionnalités, z = corrections.

## [V0.8.5] - 2026-12-11

### Corrections
- Fond des zones : WPF continuait de retirer l'option « fenêtre transparente ». Le fond est désormais une fenêtre
  Windows simple, dessinée sans WPF (fond uni, bordure, bandeau de couleur), seule façon de s'afficher sous les icônes
  de Windows 11 24H2 et plus.
- Une icône déposée dans une zone pouvait rester là où on l'avait lâchée (sur la barre de titre) : elle est replacée
  une seconde fois peu après le dépôt.

## [V0.8.4] - 2026-12-11

### Corrections
- Fond des zones enfin visible sur Windows 11 24H2 et plus : WPF retirait à la fenêtre du fond l'option
  « fenêtre transparente » (WS_EX_LAYERED), indispensable pour s'afficher sous les icônes de ce bureau.

## [V0.8.3] - 2026-12-11

### Corrections
- Après le déplacement rapide d'une zone, ses icônes restaient en retard et chevauchaient la barre de titre :
  elles sont replacées à la fin du déplacement, et le relâchement de la souris n'est plus pris pour un dépôt d'icône.

### Diagnostic
- Le journal décrit l'organisation des fenêtres du bureau quelques secondes après le lancement
  (calques de Windows, fond de chaque zone, position attendue), pour trouver pourquoi le fond des zones reste invisible.

## [V0.8.2] - 2026-12-11

### Corrections
- Fond des zones toujours invisible sur Windows 11 24H2 et plus : il est maintenant dessiné comme les fonds
  d'écran animés (fenêtre opaque rendue translucide en entier, coins découpés), technique compatible avec ce bureau.

## [V0.8.1] - 2026-12-11

### Corrections
- Windows 11 24H2 et plus récent : le fond des zones (et donc les couleurs du style) ne s'affichait pas.
  Sur ces versions, il est maintenant placé directement sous les icônes du bureau.

## [V0.8.0] - 2026-12-11

Refonte du rangement, à la manière de Fences : les zones utilisent les **vraies icônes du bureau**.

### Changements
- Les fichiers rangés ne sont plus cachés (fini les attributs Caché + Système) ni déplacés :
  ils restent sur le bureau, visibles et au même chemin, et les autres logiciels les trouvent normalement.
- Le fond des zones est dessiné derrière les icônes du bureau ; la barre de titre reste au-dessus.
- Glisser une icône du bureau dans une zone l'y range (à l'endroit où on la dépose) ;
  la glisser hors de la zone l'en sort. Le glisser-déposer est celui de Windows : plus d'erreur
  « Nom de fichier source et destination identiques ».
- Déplacer une zone déplace ses icônes avec elle. Les bords gauche et droit élargissent la zone ;
  sa hauteur s'adapte au nombre d'icônes.
- Sélection, nom complet, renommage (F2), ouverture, menu clic droit : ceux de Windows, puisque ce sont ses icônes.
- Clic droit sur la barre de titre > « Sortir les icônes de la zone ».
- La Corbeille et les autres icônes spéciales peuvent aussi être rangées.

### Retirés
- Zone « Bureau » et option « Masquer les icônes Windows du bureau » (les icônes non rangées restent simplement sur le bureau).
- Recherche dans une zone, zone repliable, et commande « Remettre toutes les icônes sur le bureau » (devenue inutile).
- Flou du style Acrylique (impossible derrière les icônes) : le style garde son fond clair et ses bordures.

### Migration
- Au premier lancement, les fichiers cachés par les versions précédentes sont rendus visibles et restent dans leur zone ;
  les icônes Windows du bureau sont réaffichées si elles avaient été masquées.
- L'app désactive « Organiser automatiquement » et « Aligner sur la grille » sur le bureau. Ces options sont remises à la désinstallation.

### Limites connues
- Plusieurs écrans avec des mises à l'échelle différentes : le placement peut être décalé.
- Si Windows refuse le calque derrière les icônes, le fond des zones s'affiche par-dessus les icônes (en laissant passer les clics).

## [V0.7.0] - 2026-12-10

### Nouveautés
- Sélection d'une icône par un clic : elle est mise en surbrillance et son **nom complet** s'affiche,
  même s'il est long (comme sur le bureau Windows). Clic dans le vide ou Échap pour désélectionner.
- **Renommer un fichier ou un dossier** depuis une zone : clic sur une icône déjà sélectionnée, touche F2,
  ou clic droit > « Renommer ». Entrée valide, Échap annule. Le vrai fichier est renommé, comme dans l'Explorateur ;
  l'extension masquée (raccourcis, par exemple) est conservée.
- **Tri des icônes** de chaque zone : clic droit sur la barre de titre > « Trier les icônes par » :
  ordre d'ajout, nom, type ou date de modification. Les dossiers passent en premier. Le tri est mémorisé par zone.
- Entrée ouvre l'icône sélectionnée.

## [V0.6.0] - 2026-12-10

### Nouveautés
- Choix du style des zones dans la configuration :
  - **Classique** : le style d'origine ;
  - **Acrylique** : verre dépoli, le fond d'écran est flouté derrière la zone ;
  - **Minimaliste** : aucun fond au repos, seul le titre souligné reste visible, le fond apparaît au survol ;
  - **Cartes** : fond sombre, bandeau et pastille de couleur propres à chaque zone.
- Couleur par zone : clic droit sur la barre de titre > « Couleur de la zone ».
- Zone repliable : flèche à gauche du titre (ou clic droit > « Replier la zone »). La zone se réduit à sa barre
  de titre et retrouve sa taille en la dépliant. L'état est mémorisé.
- Nombre d'icônes affiché dans la barre de titre (désactivable). Pendant une recherche, il indique « trouvées/total ».

### Limites connues
- Style Acrylique : le flou utilise une fonction Windows non documentée. Selon la version de Windows,
  les coins du flou peuvent rester carrés ou le déplacement être moins fluide.

## [V0.5.0] - 2026-12-10

Corrections issues de l'audit de code et de sécurité.

### Sécurité
- Mise à jour automatique : chaque release publie un fichier `SHA256SUMS.txt`, et l'installateur téléchargé
  n'est lancé que si son empreinte correspond. Les téléchargements ne sont acceptés que depuis GitHub en HTTPS,
  dans un dossier temporaire au nom aléatoire.
- Les attributs de fichiers ne sont modifiés que pour des éléments du Bureau.
- Workflows GitHub : permissions en lecture seule pour la compilation, nom du tag passé par variable
  d'environnement, mises à jour des actions suivies par Dependabot.

### Fiabilité
- La configuration précédente est gardée en `config.json.bak` et sert de secours si le fichier principal
  devient illisible.
- Nouveau menu « Réparer les icônes invisibles… » : retrouve les éléments du bureau restés cachés sans être
  dans une zone et propose de les rendre visibles.
- Les éléments cachés par l'app mais rangés dans aucune zone sont rendus visibles au lancement.
- Glisser une icône d'une zone vers l'Explorateur crée maintenant une copie visible.
- Journal d'erreurs dans `%LOCALAPPDATA%\Windows4Windows\logs`, accessible depuis le menu.
- Après une erreur inattendue, l'app prévient, enregistre et redémarre au lieu de continuer sans rien enregistrer.

### Note
- La V0.4.2 ne publiait pas d'empreinte : la mise à jour vers la V0.5.0 depuis la V0.4.2 se fait encore
  sans vérification. Les suivantes seront vérifiées.

## [V0.4.2] - 2026-12-10

### Changements
- Les fichiers et dossiers rangés dans une zone **ne sont plus déplacés** : ils restent à leur chemin
  sur le bureau, et les logiciels qui les utilisent les retrouvent. Ils deviennent « protégés »
  (attributs Caché + Système), donc invisibles sur le bureau, même quand l'Explorateur affiche les fichiers cachés.
- Au lancement, les éléments que les versions précédentes avaient déplacés dans AppData sont remis
  à leur place d'origine automatiquement.
- Ils redeviennent visibles si on les retire de la zone, si on supprime la zone, avec « Remettre toutes
  les icônes sur le bureau » ou à la désinstallation.

### Corrections
- Le champ de recherche est maintenant sous la barre de titre : une zone d'une seule colonne
  reste déplaçable par sa barre.
- Barre de défilement plus fine et grille ajustée : les noms ne sont plus coupés par la barre de défilement.

### Limites connues
- Si l'option Windows « Masquer les fichiers protégés du système » est décochée, les éléments rangés
  restent visibles en semi-transparence sur le bureau.

## [V0.4.1] - 2026-12-10

### Nouveautés
- Recherche dans une zone surchargée : quand toutes les icônes ne tiennent pas dans la zone,
  un champ « Rechercher… » apparaît dans sa barre de titre.
- Le contenu se filtre au fur et à mesure de la saisie, sans tenir compte des majuscules ni des accents.
- Entrée ouvre le premier résultat, Échap efface la recherche.

## [V0.4.0] - 2026-12-10

### Nouveautés
- Nouvelle icône de l'application (grille de zones), dans la zone de notification, l'Explorateur et l'installateur.
- Installateur `Windows4Windows-Setup-Vx.y.z.exe` : installation sans droits administrateur,
  raccourci dans le menu Démarrer, option de lancement avec Windows, désinstallation depuis les Paramètres Windows.
- La désinstallation remet automatiquement sur le bureau les fichiers rangés dans les zones.
- Mises à jour automatiques : l'app vérifie les nouvelles versions sur GitHub au lancement puis chaque jour,
  affiche la note de version et, si vous acceptez, télécharge et installe la mise à jour puis redémarre.
  Boutons « Plus tard » et « Ignorer cette version ».
- Menu « Rechercher les mises à jour » dans l'icône près de l'horloge, et option pour désactiver la vérification
  dans la configuration.

### Limites connues
- La mise à jour automatique fonctionne avec la version installée. La version portable (.exe seul)
  ouvre la page de téléchargement.

## [V0.3.0] - 2026-12-10

### Nouveautés
- Double-clic sur le nom d'une zone pour la renommer directement (Entrée pour valider, Échap pour annuler).
- Aimantation du redimensionnement : la taille des zones se cale sur la grille des icônes, en largeur et en hauteur.
- Aimantation du déplacement : les zones s'alignent entre elles (bords alignés ou côte à côte)
  et sur les bords de l'écran.
- Maintenir Alt pendant un déplacement ou un redimensionnement désactive l'aimantation.
- Menu « Configuration… » (icône près de l'horloge ou clic droit sur une barre de titre) :
  - couleur des zones (palette ou code couleur),
  - opacité du fond au repos et au survol de la souris, avec transition douce,
  - arrondi des coins,
  - activation de l'aimantation (grille et alignement),
  - lancement automatique à l'ouverture de session.
- Les réglages s'appliquent immédiatement à toutes les zones et sont mémorisés.

## [V0.2.3] - 2026-12-10

### Changements
- Une icône du bureau glissée dans une zone est maintenant **déplacée** dans un dossier de rangement
  (%LOCALAPPDATA%\Windows4Windows\Zones). Elle n'apparaît donc plus du tout sur le bureau,
  même quand l'Explorateur affiche les fichiers cachés.
- Elle retourne à sa place d'origine sur le bureau si on la retire de la zone ou si on supprime la zone.
  Elle reste rangée quand on quitte l'app.
- Nouveau menu « Remettre toutes les icônes sur le bureau… » dans l'icône près de l'horloge
  (à utiliser avant de désinstaller l'app).
- Les fichiers cachés par la V0.2.2 sont automatiquement rendus visibles au lancement.

### Limites connues
- Les icônes du bureau public (communes à tous les utilisateurs) ne peuvent pas être déplacées
  sans droits administrateur : elles restent aussi sur le bureau.
- Un fichier rangé n'est plus dans le dossier Bureau : s'il était sauvegardé par OneDrive via le Bureau,
  il ne l'est plus tant qu'il est rangé.

## [V0.2.2] - 2026-12-10

### Nouveautés
- Une icône du bureau rangée dans une zone n'apparaît plus en double sur le bureau Windows :
  l'app lui met l'attribut « Caché » tant qu'elle est dans une zone. Le fichier ne bouge pas.
- Elle redevient visible sur le bureau si on la retire de la zone, si on supprime la zone ou quand on quitte l'app.
  Elle est cachée de nouveau au prochain lancement.
- Les fichiers que l'utilisateur avait déjà cachés lui-même ne sont jamais modifiés.

### Limites connues
- Si l'Explorateur affiche les fichiers cachés, ces icônes restent visibles en semi-transparence sur le bureau.
- Les icônes du bureau public (communes à tous les utilisateurs) ne peuvent pas être cachées sans droits administrateur.

## [V0.2.1] - 2026-12-10

### Corrections
- L'app ne peut plus être lancée deux fois : la seconde fois, un message indique qu'elle tourne déjà.
- La zone « Bureau » disparaît quand on réaffiche les icônes Windows du bureau.
  Elle revient, avec les icônes non rangées, si on les masque à nouveau.

## [V0.2.0] - 2026-12-10

### Nouveautés
- Plusieurs zones : « Nouvelle zone » depuis l'icône près de l'horloge ou le clic droit sur la barre de titre.
- Clic droit sur la barre de titre : renommer ou supprimer la zone (les fichiers ne sont jamais supprimés).
- Les icônes du bureau se rangent dans les zones par glisser-déposer, depuis le bureau ou d'une zone à l'autre.
- Double-clic sur une icône pour l'ouvrir. Clic droit : ouvrir, ouvrir l'emplacement, retirer de la zone.
- Option « Masquer les icônes Windows du bureau » : les icônes ne sont plus visibles que dans les zones.
  Celles qui ne sont rangées nulle part, et les nouveaux fichiers du bureau, vont dans une zone « Bureau ».
- Les icônes Windows sont toujours réaffichées quand on quitte l'app.
- Zones, positions, tailles et contenu sont mémorisés et restaurés au redémarrage
  (fichier %APPDATA%\Windows4Windows\config.json).
- Un fichier renommé ou supprimé sur le bureau est mis à jour dans sa zone.
- Alt+F4 ne ferme plus une zone par accident.

### Limites connues
- Sans l'option de masquage, une icône rangée reste aussi visible sur le bureau Windows.
- Pas encore de réorganisation des icônes à l'intérieur d'une zone (ordre d'ajout).

## [V0.1.1] - 2026-12-10

### Corrections
- La zone ne s'agrandit plus en plein écran quand on double-clique sur sa barre de titre ou sur un bord.
- La zone n'est plus redimensionnée automatiquement quand on la place contre un bord de l'écran (ancrage Snap de Windows).
- Les raccourcis Windows+Flèches n'agrandissent ni ne réduisent plus la zone.

## [V0.1.0] - 2026-12-10

### Nouveautés
- Première zone posée sur le bureau, avec un fond sombre semi-transparent.
- La zone se déplace en la tenant par sa barre de titre.
- La zone s'étire par ses bords et ses coins.
- La zone reste derrière les autres fenêtres et n'apparaît ni dans la barre des tâches ni dans Alt+Tab.
- Icône dans la zone de notification (près de l'horloge) avec le numéro de version et « Quitter ».

### Limites connues
- Une seule zone, pas encore d'icônes à l'intérieur (prévu en V0.2.0).
- La position et la taille ne sont pas encore mémorisées au redémarrage.
- La zone disparaît avec « Afficher le bureau » (Windows+D), comme les autres fenêtres.
