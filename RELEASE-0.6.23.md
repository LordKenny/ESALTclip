## Native Engine Selection
- ESALT Core sélectionné : plus de bascule automatique vers FFmpeg, y compris au démarrage ou après les highlights.
- Affichage explicite du moteur actif et de la cause d'échec natif.
- FFmpeg n'est plus requis au démarrage du replay natif ; il reste utilisé pour l'export des pistes audio séparées et les autres outils de montage.
- Test automatique de la politique de sélection du moteur.

La cause exacte d'une initialisation native échouée dépend du journal de la machine ; le correctif empêche le changement silencieux de moteur.