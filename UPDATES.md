# Mises à jour — 0.3.8

Première étape : vérification asynchrone au lancement et toutes les heures, préférence indépendante, affichage uniquement dans ESALT Clip. Aucun téléchargement, son, popup ou redémarrage automatique. Le bouton ouvre la release officielle sur demande. Installation manuelle de l'archive pour cette étape, pas de remplacement automatique des binaires.

GitHub Actions compile sous Windows x64 et prépare une archive autonome .NET (FFmpeg non inclus) avec son SHA-256. Un tag vX.Y.Z correspondant à la version du csproj crée un brouillon de release, à publier après test manuel.

Tests avant publication : lancer avec replay actif, vérifier absence de perte de focus et de son, tester hors ligne, désactiver la recherche sans redémarrage du replay, fermer pendant une requête, vérifier qu'une release brouillon/préversion n'est pas proposée, puis tester le ZIP et la compatibilité FFmpeg.
