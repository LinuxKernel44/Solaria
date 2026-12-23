# Solaria

Jeu Android en monde ouvert et bac à sable, sur une île ensoleillée de 4 × 4 km où **tout se creuse**.

| | |
|---|---|
| ![Le village](docs/village.jpg) | ![Les champs de lavande](docs/lavande.jpg) |
| ![Un trou à la pelle](docs/creuser.jpg) | ![Le canyon et son arche](docs/canyon.jpg) |

*Captures prises sur un Galaxy S10.*

![Carte de l'île](design/map/carte_v2.png)

## Ce qu'on y fait

- Explorer : prairies, grande forêt, champs de lavande, jungle, savane, canyon, marais, montagnes enneigées, lagon, et un grand labyrinthe de haies.
- Creuser sans limite (jusqu'à 500 m) : tranchées, tunnels, grottes. La terre ramassée sert à reboucher, jamais au-dessus du sol d'origine. L'eau envahit ce qui est creusé sous son niveau.
- Casser arbres, rochers et bâtiments ; les haies du labyrinthe repoussent.
- Conduire la voiture et le quad, naviguer.
- Fabriquer de meilleurs outils, trouver les trésors enfouis.
- Deux modes : **créatif** (tout illimité) ou **survie** légère. Jamais de nuit, météo complète.

Prévu plus tard : avion, parapente, monture, grenades, blocs surprise souterrains, tir à la première personne et jeu à deux.

## Installer

Télécharger l'APK de la dernière [release](../../releases) et l'ouvrir sur le téléphone (Android 10 ou plus, 64 bits, Vulkan).
Pensé pour les Snapdragon 8 Elite Gen 5 et 8 Gen 3, qui démarrent en « Qualité » ; les autres puces démarrent en « Léger ».
Le réglage se change dans MENU → Réglages, avec la limite d'images (30, 60, 90, 120 ou celle de l'écran).

Mesuré sur un Galaxy S10 (Exynos 9820, 2019), seul appareil testé : 41 à 60 images/s en « Léger », 45 à 47 en « Qualité »,
30 à 38 en « Maximum ». Les Snapdragon visés n'ont pas encore été mesurés.

## Commandes

| Action | Tactile | Manette |
|---|---|---|
| Se déplacer | joystick (pousser au-delà du cercle pour courir) | stick gauche |
| Regarder | glisser le doigt | stick droit |
| Creuser / frapper | CREUSER, FRAPPER | gâchette droite |
| Reboucher | REBOUCHER | gâchette gauche |
| Sauter, nager vers le haut, frein | SAUT | A |
| Monter, ouvrir, cueillir | bouton contextuel | X |
| Changer d'outil | Pelle / Hache / Pioche | LB, RB |
| Menu, carte | MENU, CARTE | Start, Select |

## Construire

Unity 6000.7.1f1 avec le module Android, NDK r27c, JDK 17.

```bash
tools/build.sh setup dev                 # configure le projet puis construit l'APK d'essai
tools/build.sh essai                     # APK pilotable par fichier, pour les essais sur appareil
tools/build.sh bureau                    # version Linux d'essai (jamais distribuée)
tools/build.sh release 0.1.0 1           # APK signé (clé hors dépôt)
```

Le monde (relief, eaux, sols, lieux) est généré par `design/map/generate_map.py`, les textures par `tools/build_textures.py`.

## Crédits

Matières et photos de feuilles : [ambientCG](https://ambientcg.com), domaine public (CC0). Le reste (modèles, sons, carte) est généré par le code de ce dépôt.
