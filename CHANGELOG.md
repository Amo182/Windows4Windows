# Notes de version

Toutes les évolutions de Windows4Windows, version par version.
Numérotation **Vx.y.z** : x = version majeure, y = nouvelles fonctionnalités, z = corrections.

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
