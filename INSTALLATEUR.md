# Installateur ESALT Clip — Windows x64

GitHub Actions compile le ZIP portable et le setup à partir du même dossier publié (.NET 10 autonome). Le setup et son SHA-256 sont disponibles dans l'artifact ESALTClip-Setup-win-x64, puis dans GitHub Releases lors d'une publication validée. Nom fixe : ESALTClip-Setup-win-x64.exe.

Installation pour l'utilisateur courant, sans droits administrateur, dans %LOCALAPPDATA%\Programs\ESALT Clip. Raccourci menu Démarrer systématique ; deux tâches facultatives, décochées par défaut : icône sur le bureau et démarrage à l'ouverture de session Windows. Le lancement à la fin de l'installation est également facultatif. Fermer ESALT avant d'installer ou désinstaller. Un nouvel installateur permet de modifier les tâches.

Le setup conserve les paramètres, clips et le magasin des mises à jour portables. Les mises à jour installées utilisent uniquement le sous-dossier Updates du répertoire programme, avec le même mécanisme SHA-256 et redirection via l'exécutable initial. La désinstallation retire les raccourcis et ce magasin dédié ; ne pas y stocker de données personnelles. Le chemin fixe évite de casser la redirection. Une version portable reste indépendante.

FFmpeg/FFprobe ne sont pas redistribués dans ce setup. Installez une distribution compatible ddagrab/gfxcapture, par exemple via winget install --id Gyan.FFmpeg.Shared --exact --source winget. Aucun téléchargement de dépendance ni modification du PATH par l'installateur. Le runtime .NET est inclus. Le setup non signé peut provoquer un avertissement SmartScreen ; vérifier le SHA-256 GitHub.

Compilation locale : Windows, SDK .NET 10, Inno Setup 6. Exécuter .\Build-Setup.ps1. Le résultat est dans ESALT-Setup sur le bureau. -StageDir permet d'utiliser un dossier déjà publié ; -InnoCompiler et -OutputDir sont facultatifs.

Validation CI : installation silencieuse, raccourcis bureau/démarrage/menu, réinstallation sans tâches puis avec tâches, désinstallation et préservation d'un fichier témoin portable. Tests unitaires de séparation des magasins. Le test ne lance pas l'application et ne simule pas une ouverture de session réelle. Vérifier manuellement l'interface, le démarrage Windows, la capture et la mise à jour depuis une installation réelle.
