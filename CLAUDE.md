# Ampleur

Logiciel Windows 10 / 11 qui montre ce qui remplit un disque et le nettoie. Fait pour n'importe quel PC (l'utilisateur, ses amis) : aucun chemin propre à ce PC dans le code.

## Technique
- C# / WPF, .NET Framework 4.8 (déjà présent dans Windows) : un seul `Ampleur.exe` portable d'environ 200 Ko, sans installation.
- `src/Moteur` : `Native` accès Windows, `Scanner` analyse multithread, `Places` emplacements et garde-fou `CanDelete`, `Sources` rattache chaque octet à une seule origine, `Insight` évolution, `Cleaner` règles de nettoyage, `Control` suppression directe, journal, performances, santé et services, `Apps` jeux, applis, démarrage, outils Windows et doublons, `Updater` mise à jour.
- `src/Interface` : `MainWindow` (menu, analyse, actions communes), `PagesEspace` (Comprendre), `PagesNettoyer` (Faire de la place), `PagesControle` (Contrôler), `Theme.xaml` styles, `Visuals.cs` lignes et graphiques.
- Demande les droits administrateur au lancement ; si refusé, continue en mode limité. Le profil et le SID de la personne sont transmis à l'instance élevée.
- Données : `%LOCALAPPDATA%\Ampleur` (historique des dossiers pour « A grossi depuis », journal des suppressions).

## Règles à garder
- Coché d'office = se recrée tout seul, sans perte. Tout le reste va dans « À vérifier », jamais coché.
- Ne jamais suivre un lien ou une jonction. Un élément temporaire n'est supprimé que si TOUT son contenu est ancien (création et modification).
- Suppressions à la main : directes et définitives (demande de l'utilisateur), toujours derrière `Places.CanDelete` et une confirmation qui liste les éléments.
- Le total des sources doit toujours être égal à l'espace utilisé du disque (`Tests.exe analyse` le vérifie).
- Doublons : il reste toujours au moins une copie. Processus de Windows : jamais arrêtables.
- Pas de « boost RAM », pas de nettoyage du registre : inutile ou risqué.

## Compiler et tester
- `powershell -File scripts/compiler.ps1` : tests, puis `dist/Ampleur.exe`.
- `tests` travaille sur un faux compte dans un dossier temporaire ; `Tests.exe analyse` lit le vrai disque sans rien modifier.
- `Ampleur.exe --sans-admin --capture <dossier>` enregistre une image de chaque page (mettre `AMPLEUR_DATA` sur un dossier temporaire). Avec deux fichiers `ampleur-temoin-*.bin` identiques de plus de 10 Mo dans ce dossier, il teste aussi une vraie suppression.

## Publier une version
- Écrire `release-notes/vX.Y.Z.md`, puis `python scripts/release.py X.Y.Z` : version, commit, tag ; GitHub Actions teste, compile et publie.
- `src/Moteur/Updater.cs` : l'app propose la dernière release, vérifie l'empreinte SHA-256 donnée par GitHub, remplace l'exe et redémarre. La pièce jointe doit toujours s'appeler `Ampleur.exe`. La 1.0.0 n'a pas la mise à jour.

## État
- Dépôt public `Zelyvaro/Ampleur`. L'exécutable n'est pas signé : SmartScreen prévient au premier lancement.
- Mode administrateur pas encore essayé : Windows.old, composants DISM, réparation, optimisation du disque, services, veille prolongée, points de restauration.

## Logo (depuis le 2026-12-25)
Les images viennent de `../ZelyHub/logos/nouveaux/` et sont posées partout par `python ../ZelyHub/logos/poser.py`. Ne pas redessiner le logo ni reprendre les anciens générateurs.
