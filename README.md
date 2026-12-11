# Windows4Windows

Ranger ses icônes de bureau dans des zones (dans l'esprit de Fences), gratuitement.

## Installer

1. Ouvrir la page [Releases](../../releases) et prendre la dernière version.
2. Télécharger `Windows4Windows-Setup-Vx.y.z.exe` et le lancer (pas besoin de droits administrateur).
   Windows peut afficher « Windows a protégé votre ordinateur » car l'app n'est pas signée :
   cliquer sur **Informations complémentaires**, puis **Exécuter quand même**.
3. L'app se met ensuite à jour toute seule : elle prévient quand une nouvelle version est disponible.

Version portable : `Windows4Windows-Vx.y.z.exe` se lance sans installation (sans mise à jour automatique).

Pour quitter : clic droit sur l'icône près de l'horloge, puis **Quitter**.

### Utilisation

- Glisser une icône du bureau dans une zone l'y range ; la glisser hors de la zone l'en sort.
- Les fichiers ne sont ni déplacés ni cachés : ce sont les vraies icônes du bureau, alignées dans la zone.
- Déplacer une zone (par sa barre de titre) déplace ses icônes. Ses bords gauche et droit l'élargissent ;
  sa hauteur suit le nombre d'icônes.
- Au premier lancement, l'app désactive « Organiser automatiquement les icônes » et « Aligner les icônes sur la grille »
  (sinon Windows replacerait les icônes). Ces options sont remises à la désinstallation.

### Icônes devenues invisibles

Les versions V0.4.2 à V0.7.0 cachaient les fichiers rangés (attributs Caché + Système). Depuis la V0.8.0,
ils sont rendus visibles au lancement. Si une icône reste invisible :

1. Menu de l'icône près de l'horloge > **Réparer les icônes invisibles…** ;
2. ou, sans l'app, dans une invite de commandes : `attrib -h -s "%USERPROFILE%\Desktop\nom de l'élément"`.

Le journal d'erreurs se trouve dans `%LOCALAPPDATA%\Windows4Windows\logs` (menu > **Ouvrir le journal d'erreurs**).
Pour désinstaller : Paramètres Windows > Applications. Les icônes restent sur le bureau, à leur place.

## Feuille de route

| Version | Contenu |
|---|---|
| V0.1.x | Socle : une zone déplaçable, étirable, posée sur le bureau |
| V0.2.x | Plusieurs zones, icônes du bureau dedans, mémorisation des positions |
| V0.3.x | Aimantation automatique, menu de configuration couleur/transparence, transparence au survol |
| V1.0.0 | Lancement avec Windows, installeur, première version publique |

## Versions et notes de version

- La version est définie à un seul endroit : `Directory.Build.props`.
- Chaque version a sa section dans [CHANGELOG.md](CHANGELOG.md).
- Publier une version : onglet **Actions** > **Publication** > **Run workflow** (ou créer le tag `Vx.y.z`).
  La compilation fabrique le `.exe` et crée la release avec la note de version tirée du CHANGELOG.

## Pour les développeurs

Application C# / WPF sur .NET 8 (`src/Windows4Windows`).

```
dotnet build src/Windows4Windows/Windows4Windows.csproj
```
