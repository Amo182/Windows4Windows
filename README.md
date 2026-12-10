# Windows4Windows

Ranger ses icônes de bureau dans des zones (dans l'esprit de Fences), gratuitement.

## Télécharger et lancer

1. Ouvrir la page [Releases](../../releases) et prendre la dernière version.
2. Télécharger `Windows4Windows-Vx.y.z.exe`.
3. Double-cliquer dessus. Aucune installation n'est nécessaire.
   Windows peut afficher « Windows a protégé votre ordinateur » car l'app n'est pas signée :
   cliquer sur **Informations complémentaires**, puis **Exécuter quand même**.
4. Pour quitter : clic droit sur l'icône près de l'horloge, puis **Quitter**.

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
