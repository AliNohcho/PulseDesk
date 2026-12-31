# PulseDesk

Application de bureau et overlay Windows 11 léger, sécurisé et ultra-rapide (C# / WPF, .NET Framework 4.8 x64, zéro dépendance externe).

## Aperçus

### Mode Widget étendu (multi-colonnes & redimensionnable)
![PulseDesk Mode Widget](screenshots/widget-dashboard.png)

### Mode Édition (glisser-déposer, ordre, taille S/M/L et largeur 1 col / Large)
![PulseDesk Mode Édition](screenshots/widget-edit-layout.png)

### Mode Compact
![PulseDesk Mode Compact](screenshots/mode-compact.png)

### Panneau de personnalisation (multilingue, profils indépendants, sélecteur d'écran & G/D)
![PulseDesk Paramètres](screenshots/settings-panel.png)

### Intégration directe sur la barre des tâches Windows 11
**Capsule sombre intégrée :**
![PulseDesk Barre des tâches Capsule](screenshots/taskbar-capsule.png)

**Fond transparent adaptatif :**
![PulseDesk Barre des tâches Transparente](screenshots/taskbar-transparent.png)

**Mode Scindé (`G + D`) avec fond transparent adaptatif sur écran vertical :**
![PulseDesk Barre des tâches Scindée](screenshots/taskbar-split.png)

## Fonctionnalités

- **Multilingue (5 langues intégrées)** : **English**, **Français**, **Deutsch**, **Español** et **Русский** avec changement instantané dans les Paramètres ou la zone de notification (unités, dates, météo Open-Meteo et statuts traduits en direct).
- **3 modes à profils indépendants** (*Widget étendu*, *Compact* et *Sur barre*) : chaque mode mémorise ses propres modules, opacité, échelle globale, position, dimensions, verrouillage et ordre.
- **Intégration directe dans la barre des tâches Windows 11** (`Shell_TrayWnd` et `Shell_SecondaryTrayWnd`) :
  - Choix de l'écran en multi-écrans (`E1`, `E2`…, menu zone de notification et Paramètres).
  - Position **Gauche**, **Droite**, **Scindé (`G + D`)** (pour encadrer les icônes centrées sur un écran vertical) ou **Libre**.
  - **Icônes compactes empilées** (icône au-dessus du `%` pour les périphériques et l'audio) et **anti-chevauchement dynamique** (détection UIA mise en cache des icônes, du bouton Démarrer, de l'horloge et des notifications avec réduction automatique si l'espace se réduit).
  - **Fond transparent adaptatif** au thème clair/sombre Windows (`SystemUsesLightTheme`).
- **Télémétrie matérielle & système à très faible empreinte (~17 Mo Working Set, ~0,02% CPU)** :
  - **CPU (charge, fréquence & température via AMD ADL2 / ACPI) / RAM / Disques / Top 3 Processus** (`GetSystemTimes`, `CallNtPowerInformation`, `NtQuerySystemInformation`, `GlobalMemoryStatusEx`).
  - **GPU AMD/Direct3D** (`atiadlxx.dll` + `pdh.dll` + registre).
  - **Réseau & Ping** (débits `↓`/`↑` en Mo/s ou Mbit/s, cumul session, ping asynchrone `1.1.1.1`).
  - **Batteries périphériques sans fil** : Logitech HID++ 2.0 (`0x046D`), HyperX Cloud III Wireless (`0x03F0:0x05B7`), Sony DualSense (`0x054C`), Bluetooth PnP et batterie système.
  - **Alertes respectueuses du plein écran** : les notifications *batterie faible*, *GPU chaud* et *minuteur Focus* sont automatiquement différées tant qu'un jeu ou une vidéo plein écran (exclusif ou sans bordure) est actif sur n'importe quel écran.
  - **Audio Core Audio COM**, **Météo Open-Meteo (HTTPS)**, **Minuteur Focus**, **Actions rapides** (Verrouiller, Anti-veille, Plans d'alimentation).
- **Modularité complète** : grille responsive multi-colonnes (`Auto`, `1`, `2`, `3`), glisser-déposer (`✥`), taille par carte (`S / M / L`) et largeur (`1 col / Large`), raccourcis globaux `Alt+P` (Afficher/Masquer) et `Ctrl+Alt+P` (Mode Fantôme).

## Téléchargement & Compilation

Téléchargez directement `PulseDesk.exe` depuis la page [Releases](https://github.com/AliNohcho/PulseDesk/releases), ou compilez depuis les sources (Windows + `.NET Framework 4.8` / MSBuild) :

```powershell
.\build.ps1
```

L'exécutable est généré dans `bin\Release\PulseDesk.exe`.
