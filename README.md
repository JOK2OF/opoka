<p align="center"><img src="docs/logo.png" width="96" alt="OPOKA"></p>

# OPOKA — Windows Performance & Customization Suite

Logiciel Windows natif (C# / .NET 10 / WPF) pour optimiser, personnaliser, surveiller et benchmarker un PC —
avec des modifications **réellement appliquées**, **toujours affichées avant application**, **journalisées** et **restaurables**.

<p align="center"><a href="https://github.com/JOK2OF/opoka/releases/latest"><b>⬇ Télécharger OPOKA pour Windows 10 / 11</b></a> — un seul <code>OPOKA.exe</code>, rien à installer.</p>

![Hardware](docs/hardware.png)

---

## Démarrage rapide

| Je veux… | Commande |
|---|---|
| Lancer la version compilée | `dist\OPOKA\OPOKA.exe` (aucun .NET à installer, exécutable autonome) |
| Installer (par utilisateur, sans admin) | `powershell -ExecutionPolicy Bypass -File dist\OPOKA\Install-OPOKA.ps1` |
| Désinstaller | Paramètres Windows › Applications › OPOKA, ou `Uninstall-OPOKA.ps1` (`-RemoveData` pour effacer aussi l'historique) |
| Recompiler + tester + publier | `powershell -ExecutionPolicy Bypass -File build.ps1` |
| Lancer en développement | `dotnet run --project src/Opoka.App` |
| Tests | `dotnet test tests/Opoka.Tests` |

**Prérequis de compilation :** Windows 10 2004+ / 11, SDK .NET 10 (`dotnet --version` ≥ 10.0). Aucune dépendance tierce :
seuls `System.Diagnostics.PerformanceCounter`, `System.ServiceProcess.ServiceController` (Microsoft) et xUnit (tests).

### Mode administrateur
OPOKA démarre **en utilisateur standard** (manifeste `asInvoker`, principe du moindre privilège).
Les actions qui l'exigent sont marquées `ADMIN` et bloquées proprement ; le bouton **Restart as administrator**
(barre latérale) relance OPOKA élevé via l'invite UAC et rouvre la même page. Nécessitent l'admin :
tweaks HKLM (GPU scheduling, télémétrie, services…), nettoyage de `C:\Windows\Temp`, points de restauration,
entrées de démarrage « tous les utilisateurs », et la capture FPS (ETW).

---

## Architecture

```
OPOKA/
├─ src/Opoka.Core/          ← toute la logique système (aucune dépendance UI)
│  ├─ Common/               chemins, JSON atomique, logs, élévation, ProcessRunner, version Windows, réglages
│  ├─ Tweaks/               Tweak (contrat), RegistryTweak, StringFlagTweak, TweakCatalog (50 tweaks), TweakEngine
│  ├─ Backup/               HistoryStore (journal), RestorePoint
│  ├─ Presets/              PresetManager (8 presets intégrés + presets utilisateur JSON validés)
│  ├─ Debloat/              AppCatalog (base de connaissance), AppManager (Store + programmes Win32)
│  ├─ Monitoring/           SystemInfo, HardwareMonitor, GpuSensors (AMD ADL / NVIDIA NVML / compteurs Windows), PresentMonSource
│  ├─ Benchmark/            enregistrement, statistiques FPS, stockage, export
│  ├─ Startup/ Cleanup/ Power/ Services/ Network/ Scan/
├─ src/Opoka.App/           ← WPF : thème, contrôles, pages, overlay. N'écrit jamais dans le système directement.
│  ├─ Themes/Theme.xaml     design system (palette, typo, boutons, toggles, listes, scrollbars…)
│  ├─ Controls/             Sparkline, RingGauge, PixelLogo, MetricCard (dessin direct, aucune lib de graphes)
│  ├─ Infrastructure/       Ui (dialogues, toasts), ApplyFlow (revue → confirmation → application → résultat)
│  ├─ Pages/                15 pages
│  └─ Overlay/              OverlayView, OverlayWindow, OverlayController
├─ tests/Opoka.Tests/       tests xUnit (moteur, sauvegarde/restauration registre, presets, stats FPS, capteurs réels)
├─ installer/               Install-OPOKA.ps1 / Uninstall-OPOKA.ps1
└─ build.ps1
```

**Choix techniques.** WPF plutôt que WinUI 3 : rendu personnalisé complet (chrome, overlay transparent click-through,
dessin direct des graphes), packaging en un seul exe, et maturité. Async/await partout pour ne jamais bloquer l'UI.

### Le moteur de tweaks (cœur)
Chaque tweak implémente le contrat `Tweak` : `Id, Name, Category, Description, Explanation, Impact, Risk, RequiresAdmin,
Restart, Compatibility, CurrentStateText, TargetStateText, GetState(), CaptureAsync(), ApplyAsync(), UndoAsync(backup), Validate()`.

`TweakEngine` est **l'unique chemin** de modification du système, y compris pour les presets, les services et les plans d'alimentation :

1. compatibilité (build Windows, clé/service présent) → 2. état actuel → 3. **plan affiché à l'utilisateur** (décochable) →
4. **sauvegarde exacte** de la valeur d'origine (type + données, ou « absente » + clés créées) → 5. confirmation →
6. application → 7. **vérification** (relecture) → 8. journal (`%APPDATA%\OPOKA\history.json`) →
9. en cas d'échec : **rollback automatique** de ce tweak → 10. restauration possible depuis *Backup & Restore*.

Un sémaphore refuse toute opération concurrente ; une instance unique (mutex) empêche deux OPOKA en parallèle.
La restauration supprime uniquement les clés qu'OPOKA a créées, et seulement si elles sont restées vides.

---

## Fonctionnalités réellement implémentées

| Page | Ce qui fonctionne |
|---|---|
| **Dashboard** | Infos système réelles (PC, Windows/build, CPU, cœurs/threads, GPU, VRAM, RAM, disques, uptime), état du PC, recommandations, 4 tuiles live (CPU/GPU/RAM/réseau) avec anneau, courbe et min/max, actions rapides |
| **PC Scan** | Analyse lecture seule : version Windows, droits, tweaks DEFAULT non appliqués, GPU scheduling, Game DVR, plan d'alimentation, apps Store/programmes, apps optionnelles installées, démarrage, espace disque, fichiers temporaires, RAM, changements OPOKA actifs. Chaque résultat : catégorie, actuel/recommandé, impact, risque, explication, action |
| **Optimizer** | Vue par catégorie (8) avec progression, **plans d'alimentation** (liste, activation via le moteur, ajout Ultimate Performance, suppression des plans non intégrés), **réseau** (adaptateurs, test de latence/jitter/perte, flush DNS, reset des changements réseau OPOKA), **services** (tous listés + description ; seuls 9 services curés modifiables via le moteur) |
| **Presets** | DEFAULT, PERFORMANCE, GAMING, COMPETITIVE, LAPTOP, PRIVACY, CLEAN, CUSTOM : contenu, état, risques, admin, décochage, revue avant application. Presets utilisateur : créer, modifier, dupliquer, renommer, supprimer, **exporter/importer (JSON validé : taille, schéma, IDs connus)** |
| **Tweak Library** | 50 tweaks documentés (Performance, Gaming, Privacy, Visual, Network, Power, Windows, Services) : recherche, filtres, multi-sélection, Apply / Undo, détails, lien doc Microsoft |
| **Customization** | Mode sombre, transparence, animations, barre des tâches (alignement, boutons, widgets, recherche), Explorateur (extensions, fichiers cachés, Ce PC, menu contextuel classique, « Fin de tâche »), redémarrage d'Explorer |
| **Remove** | Apps Store (`Get-AppxPackage`) et programmes Win32 (registre Uninstall). Listes Recommended / Gaming / Minimal / Privacy / Custom qui **pré-cochent seulement**. Pour chaque app connue : description, pourquoi, conséquences. Apps protégées (Store, App Installer, frameworks, Xbox Identity, sécurité, pilotes…) non sélectionnables. Suppression via `Remove-AppxPackage` (utilisateur courant, réinstallable via le Store), désinstallation Win32 via le désinstalleur officiel du logiciel |
| **Startup** | Clés Run HKCU/HKLM/WOW6432 + dossiers Démarrage, éditeur, emplacement, commande ; activation/désactivation **réversible** via `StartupApproved` (même mécanisme que le Gestionnaire des tâches), jamais de suppression |
| **Processes** | Nom, description, PID, CPU %, RAM, **GPU % par processus**, recherche, tri live, ouvrir l'emplacement, terminer (refusé pour les processus critiques) |
| **Cleanup** | Temp utilisateur/Windows, caches shaders DirectX/AMD/NVIDIA, rapports d'erreurs, miniatures, cache Windows Update, Corbeille : analyse, tailles, sélection, confirmation. Ne suit jamais les jonctions, ignore les fichiers en cours d'utilisation et < 1 h |
| **Hardware** | CPU (charge totale + par thread, fréquence), GPU (charge, températures edge/hotspot/VRAM, horloges core/mémoire, VRAM utilisée/totale, ventilateur, puissance si exposée), RAM, réseau (débits + pics), stockage (capacité + activité par disque) |
| **Gaming Overlay** | Fenêtre indépendante, transparente, toujours au premier plan, **click-through**, déplaçable, raccourci global configurable (Ctrl+Shift+O), modes Compact / Detailed / Benchmark, 11 métriques au choix, taille, opacité, fond, couleurs, layouts sauvegardés, aperçu live |
| **Benchmark** | Sessions nommées + notes, durée configurable, enregistrement CPU/GPU/RAM/temp + frame times (PresentMon), Avg FPS, 1 % low, 0,1 % low (si ≥ 2000 images), frame time moyen/P99/écart-type, graphiques, comparaison A/B avec deltas, export CSV/JSON |
| **Backup & Restore** | Historique complet (date, tweak, avant/après, résultat, erreur, version Windows), filtres, restaurer un tweak / un lot / tout, export CSV, point de restauration Windows, logs |
| **Settings** | Page de démarrage, notifications, couleur d'accent (4), animations (respecte le réglage Windows), fréquence de rafraîchissement, raccourci overlay, chemin PresentMon, dossiers de données/logs, à propos |

### Capteurs vérifiés sur cette machine (Ryzen 7 9800X3D + Radeon RX 9070 XT)
Températures edge / hotspot / VRAM, horloges GPU, ventilateur via **AMD ADL** (indices PMLog vérifiés par dump réel) ;
charge GPU et VRAM via les compteurs Windows « GPU Engine » / « GPU Adapter Memory » (comme le Gestionnaire des tâches) ;
CPU via « % Processor Utility » + fréquence via « % Processor Performance ».

---

## Ce qu'OPOKA ne fait volontairement pas (sécurité)
- Ne désactive **jamais** Defender, le pare-feu, l'UAC, Windows Update ni les mises à jour de sécurité.
- N'installe **aucun pilote noyau** (donc pas de température/puissance CPU — voir limites).
- Pas de « tweaks réseau » placebo (TcpAckFrequency, NetworkThrottlingIndex…), pas de promesse de FPS : les impacts
  sont qualitatifs et la page Benchmark sert à **mesurer**.
- Aucune télémétrie, aucune connexion réseau automatique ; aucun script téléchargé.
- Aucune modification silencieuse : tout passe par la revue + confirmation.

## Limites techniques connues
- **Température / puissance CPU : N/A.** Sur les CPU AMD/Intel récents elles exigent un pilote noyau (type WinRing0, signalé comme vulnérable). OPOKA l'affiche honnêtement.
- **Puissance GPU AMD :** N/A sur la RX 9070 XT (l'index ASIC power n'est pas exposé par ADL pour RDNA4).
- **NVIDIA (NVML) :** implémenté mais **non testé** (pas de carte NVIDIA sur la machine de développement).
- **FPS / frametime :** nécessitent **PresentMon** (Intel, open source, MIT) — non inclus ni téléchargé par OPOKA : indiquez son chemin dans Settings — et OPOKA lancé **en administrateur** (ETW). FPS du processus au premier plan. Syntaxe CLI 2.x puis 1.x en repli ; **non testé** ici car PresentMon n'est pas installé.
- **Overlay :** visible au-dessus des jeux en fenêtré / plein écran fenêtré ; **pas en plein écran exclusif** (limite de tout overlay sans injection — choix volontaire pour la compatibilité anti-triche).
- Le « Startup impact » du Gestionnaire des tâches n'est pas exposé publiquement → non affiché.
- Certains builds Windows 11 protègent `TaskbarDa` (Widgets) : OPOKA signale alors l'échec et ne change rien.
- La désinstallation d'apps Store n'est pas annulable automatiquement (réinstallation via le Microsoft Store).

## Reste à faire (pistes)
- Composants facultatifs Windows (DISM / `Get-WindowsOptionalFeature`) dans *Remove*.
- Tâches planifiées au démarrage dans *Startup*.
- Installateur MSI/Inno Setup signé (aucun compilateur d'installateur n'était disponible ; l'installateur PowerShell par utilisateur est fourni et testé).
- Canal de mise à jour (volontairement absent tant qu'aucune source fiable n'est configurée).
- Localisation FR de l'interface (l'UI est en anglais).
- Vérification sur matériel NVIDIA et avec PresentMon en jeu.

## Options développeur
- `--page <Key>` : ouvre une page (`Dashboard`, `Scan`, `Optimizer`, `Presets`, `Tweaks`, `Customization`, `Remove`, `Startup`, `Processes`, `Cleanup`, `Hardware`, `Overlay`, `Benchmark`, `Backup`, `Settings`).
- `--screenshot <fichier.png>` : rend la fenêtre en PNG après réception des données live, puis quitte.
- `--demo-review` (avec `--screenshot`) : ouvre la fenêtre de revue du preset GAMING sans rien appliquer.

## Données
Tout est local, dans `%APPDATA%\OPOKA` : `settings.json`, `history.json`, `presets\`, `benchmarks\`, `logs\`.

![Revue avant application](docs/review.png)
