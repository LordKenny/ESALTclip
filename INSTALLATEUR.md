# ESALT Clip 0.3.7 — Kit installateur Windows

Le kit contient les sources 0.3.7, un script de publication et un projet Inno Setup. Il ne contient pas de binaires Windows précompilés.

## Construire sur le PC développeur

- Windows x64, SDK .NET 10, FFmpeg Gyan full/shared (avec ffprobe, DLL et licences d'origine).
- Installer Inno Setup 6 : `winget install --id JRSoftware.InnoSetup -e -s winget`.
- Ouvrir PowerShell dans le dossier contenant ClipForge.csproj.
- `powershell -NoProfile -ExecutionPolicy Bypass -File .\Build-Setup.ps1`
- Le résultat sera dans le dossier ESALT-Setup du bureau.
- Si besoin : `-FFmpegBin "C:\chemin\vers\ffmpeg\bin"` et `-InnoCompiler "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"`.
- Pour inclure les sources correspondantes FFmpeg : `-CorrespondingSourceArchive "C:\chemin\sources-completes.zip"`. Voir Installer/FFmpeg-distribution.txt avant redistribution.

## Installation

L'installateur x64 est autonome : .NET Desktop Runtime, FFmpeg et FFprobe sont inclus à partir des fichiers du PC de compilation. Pas de modification du PATH ni de téléchargement pendant l'installation. Installation dans LocalAppData\Programs\ESALT Clip pour l'utilisateur courant, sans élévation requise. Raccourci menu Démarrer, raccourci bureau facultatif, désinstallation Windows. Une mise à jour utilise le même AppId et emplacement. Fermer ESALT avant d'installer ou désinstaller. Les clips et paramètres historiques ne sont pas supprimés. Pas de démarrage automatique Windows ajouté. L'option de lancement après installation est facultative.

## Validation

Compiler le setup sur Windows, tester sur une machine ou VM Windows x64 propre sans .NET ni FFmpeg dans PATH, vérifier la capture et le replay, l'installation par-dessus la version précédente, puis la désinstallation et la conservation des données. Setup non signé : SmartScreen peut avertir. Le correctif AMD n'est pas inclus. Aucun changement dans le moteur audio ou vidéo, seulement priorité aux outils FFmpeg embarqués dans le dossier ffmpeg.
