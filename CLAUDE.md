# Ampleur

Logiciel Windows 10 / 11 qui montre ce qui remplit un disque et le nettoie. Fait pour n'importe quel PC (l'utilisateur, ses amis) : aucun chemin propre à ce PC dans le code.

## Technique
- C# / WPF, .NET Framework 4.8 (déjà présent dans Windows) : un seul `Ampleur.exe` portable d'environ 200 Ko, sans installation.
- `src/Native.cs` accès Windows, `Scanner.cs` analyse multithread, `Places.cs` emplacements et garde-fou `CanDelete`, `Insight.cs` catégories / responsables / évolution, `Cleaner.cs` règles de nettoyage, `Apps.cs` jeux, applis, démarrage, outils système et doublons, `MainWindow.xaml(.cs)` interface.
- Demande les droits administrateur au lancement ; si refusé, continue en mode limité. Le profil et le SID de la personne sont transmis à l'instance élevée.
- Données : `%LOCALAPPDATA%\Ampleur\historique` (photos des dossiers pour « A grossi depuis »).

## Règles à garder
- Coché d'office = se recrée tout seul, sans perte. Tout le reste va dans « À vérifier », jamais coché.
- Ne jamais suivre un lien ou une jonction. Un élément temporaire n'est supprimé que si TOUT son contenu est ancien (création et modification).
- Suppressions à la main : toujours `Places.CanDelete`, toujours vers la corbeille.
- Pas de « boost RAM », pas de nettoyage du registre : inutile ou risqué.

## Compiler et tester
- `powershell -File scripts/compiler.ps1` : tests, puis `dist/Ampleur.exe`.
- `tests` travaille sur un faux compte dans un dossier temporaire ; `Tests.exe analyse` lit le vrai disque sans rien modifier.
- `Ampleur.exe --sans-admin --capture <dossier>` enregistre une image de chaque page (mettre `AMPLEUR_DATA` sur un dossier temporaire).

## Publier une version
- Écrire `release-notes/vX.Y.Z.md`, puis `python scripts/release.py X.Y.Z` : version, commit, tag ; GitHub Actions teste, compile et publie.
- `src/Updater.cs` : l'app propose la dernière release, vérifie l'empreinte SHA-256 donnée par GitHub, remplace l'exe et redémarre. La pièce jointe doit toujours s'appeler `Ampleur.exe`. La 1.0.0 n'a pas la mise à jour.

## État
- Dépôt public `PrimeSyntaxTiktok/Ampleur`. L'exécutable n'est pas signé : SmartScreen prévient au premier lancement.
- Mode administrateur pas encore essayé : Windows.old, composants DISM, veille prolongée, points de restauration.
