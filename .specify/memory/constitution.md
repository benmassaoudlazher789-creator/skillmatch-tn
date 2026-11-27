<!--
Sync Impact Report
- Version change: (template, non numérotée) → 1.0.0
- Principes ajoutés :
  - I. Vocabulaire interdit
  - II. Aucune Row qui déborde
  - III. Tests obligatoires
  - IV. CV jamais stocké ni journalisé
  - V. Données d'exemple marquées isSample
- Sections ajoutées : Contraintes techniques et confidentialité ; Flux de travail ; Governance
- Sections retirées : aucune
- Templates : non modifiés (ils lisent la constitution au moment de l'exécution)
- TODO différés : aucun (date de ratification = date d'adoption, 2026-11-27)
-->

# SkillMatch TN Constitution

## Core Principles

### I. Vocabulaire interdit

- Les mots suivants, et leurs formes accordées (masculin, féminin, pluriel), MUST NOT
  apparaître dans un texte affiché à l'utilisateur, dans l'application mobile comme dans
  les messages de l'API : « vérifiée », « certifiée », « prouvée », « passeport », « défi »,
  « chiffré », « robot ».
- Un test automatisé MUST contrôler l'absence de ces mots dans les textes de l'interface
  (voir `mobile/test/support/forbidden_words.dart`).

**Raison :** l'application lit un CV et calcule un score indicatif. Elle ne contrôle ni les
compétences ni les diplômes. Ces mots promettraient une garantie que le produit ne donne pas.

### II. Aucune Row qui déborde

- Toute `Row` Flutter dont le contenu peut varier (texte, liste de compétences, nombre)
  MUST placer ses enfants dans `Expanded`, `Flexible` ou `Wrap`.
- Les écrans MUST réutiliser le thème et les widgets partagés plutôt que d'en recréer.

**Raison :** les noms d'offres, d'entreprises et de compétences ont une longueur
imprévisible. Un débordement casse l'écran sur un petit téléphone ou avec une grande police.

### III. Tests obligatoires

- Chaque changement de comportement (écran, route d'API, règle métier) MUST être livré
  avec des tests qui le couvrent : tests de widgets côté Flutter, tests xUnit côté API.
- Les tests MUST NOT faire d'appel réseau : réponses simulées, base SQLite en mémoire,
  sources de données fictives.
- Un changement n'est pas terminé tant que `dart format`, `flutter analyze`,
  `flutter test`, `dotnet build` et `dotnet test` ne passent pas. C'est l'utilisateur qui
  lance ces commandes.

**Raison :** c'est un projet étudiant, développé écran par écran. Les tests empêchent un
nouvel écran de casser silencieusement les précédents.

### IV. CV jamais stocké ni journalisé (NON-NEGOTIABLE)

- Le fichier CV et le texte qui en est extrait MUST être traités en mémoire puis oubliés.
  Ils ne sont écrits ni en base, ni sur le disque, ni dans un fichier temporaire.
- Les journaux (API, application) MUST NOT contenir le contenu d'un CV, son nom de
  fichier, ni les compétences d'un candidat. Les journaux se limitent à des codes, des
  durées et des nombres.
- Un test MUST montrer que des marqueurs placés dans un CV de test n'apparaissent dans
  aucun message de journal.

**Raison :** un CV contient des données personnelles. Ne rien garder supprime le risque
de fuite plutôt que de chercher à le réduire.

### V. Données d'exemple marquées isSample

- Chaque offre et chaque formation MUST porter un indicateur `isSample` fiable : `true`
  pour une donnée fictive, `false` pour une donnée venue d'une source réelle (avec un lien
  vers l'annonce d'origine).
- Une donnée `isSample = true` MUST être affichée avec la mention « exemple ».
- Les données fictives MUST NOT reprendre comme réelles les données des maquettes (noms,
  entreprises, salaires, chiffres de recrutement, mentions d'hébergement). Elles utilisent
  des noms inventés et des liens `example.com`.
- Les sources d'exemple MUST NOT être importées hors de l'environnement de développement.

**Raison :** un candidat ne doit jamais postuler à une offre inventée en la croyant réelle.

## Contraintes techniques et confidentialité

- **Stack :** application mobile Flutter (`mobile/`), API ASP.NET Core sur .NET 10 en C#
  (`backend/`), PostgreSQL 18 sur `localhost:3000`, base `skillmatch`.
- **Interface :** entièrement en français, un seul type d'utilisateur, le candidat.
- **Secrets :** les mots de passe, clés d'API et chaînes de connexion MUST NOT être écrits
  dans un fichier du dépôt. Ils sont rangés avec `dotnet user-secrets` ou dans des
  variables d'environnement.
- **Score :** le pourcentage de correspondance est présenté comme une aide, jamais comme
  une garantie.
- **Sources externes :** une source d'offres ou de formations est appelée par un import
  planifié, jamais à chaque requête du candidat, et dans le respect de ses conditions
  d'usage et de ses limites de requêtes.
- **Design :** les écrans suivent les maquettes de `design/` et le style de
  `skillmatch_tn/DESIGN.md` (bleu nuit #10243A, crème #F7F5EF, vert #0F7F6B,
  ambre #E8A33D).

## Flux de travail

- Un écran ou une fonctionnalité à la fois.
- Un plan court MUST être validé par l'utilisateur avant d'écrire le code.
- L'assistant MUST NOT faire de commit ni de push. L'utilisateur lance lui-même le
  formatage, l'analyse, les tests et les commits.
- Les commentaires de code sont en français et expliquent pourquoi, pas seulement quoi.
- Chaque choix technique est expliqué simplement, car c'est un projet étudiant.
- Le paquet `file_picker` 13.x s'utilise sans `FilePicker.platform`.

## Governance

- Cette constitution prime sur les autres habitudes de travail. `CLAUDE.md` en donne la
  version opérationnelle et MUST rester cohérent avec elle.
- **Amendement :** toute modification passe par `/speckit-constitution`, est validée par
  l'utilisateur, et indique son impact dans le rapport en tête de fichier.
- **Versions :** MAJOR pour le retrait ou la redéfinition d'un principe, MINOR pour un
  principe ou une section ajoutés, PATCH pour une clarification de formulation.
- **Contrôle :** chaque plan et chaque revue de code MUST confirmer le respect des cinq
  principes. Un écart MUST être justifié par écrit et validé par l'utilisateur.

**Version**: 1.0.0 | **Ratified**: 2026-11-27 | **Last Amended**: 2026-11-27
