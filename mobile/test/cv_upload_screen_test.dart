import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:skillmatch_tn/features/auth/domain/auth_failure.dart';
import 'package:skillmatch_tn/features/auth/presentation/welcome_screen.dart';
import 'package:skillmatch_tn/features/cv/data/cv_picker.dart';
import 'package:skillmatch_tn/features/cv/domain/cv_file_rules.dart';
import 'package:skillmatch_tn/features/cv/presentation/cv_upload_screen.dart';

import 'support/fake_auth.dart';
import 'support/fake_cv.dart';
import 'support/forbidden_words.dart';

/// Faux sélecteur : renvoie le fichier qu'on lui a donné, sans ouvrir de
/// vraie fenêtre système. null = l'utilisateur a annulé.
class FakeCvPicker implements CvPicker {
  PickedCvFile? next;
  bool shouldFail = false;
  int calls = 0;

  @override
  Future<PickedCvFile?> pick() async {
    calls++;
    if (shouldFail) throw Exception('sélecteur indisponible');
    return next;
  }
}

void main() {
  const mega = 1024 * 1024;

  // Fichiers fictifs, propres aux tests.
  // readBytes : contenu d'exemple, lu seulement à l'envoi.
  final validPdf = PickedCvFile(
    name: 'cv_candidat.pdf',
    sizeInBytes: (1.2 * mega).round(),
    readBytes: fakePdfBytes,
  );
  const validDocx = PickedCvFile(
    name: 'cv_v2.docx',
    sizeInBytes: 350 * 1024,
    readBytes: fakePdfBytes,
  );
  const imageFile = PickedCvFile(
    name: 'photo.png',
    sizeInBytes: 1000,
    readBytes: fakePdfBytes,
  );
  const hugeFile = PickedCvFile(
    name: 'cv_lourd.pdf',
    sizeInBytes: 6 * mega,
    readBytes: fakePdfBytes,
  );

  // Grand titre de l'écran Vos compétences : sert à savoir s'il est ouvert.
  const skillsHeading = 'Vos compétences';

  late FakeCvPicker picker;
  late FakeCvApi api;
  // Faux stockage de la session : il contient un jeton d'exemple, que la
  // déconnexion doit effacer.
  late MemoryTokenStore authStore;

  // Même principe que les autres tests : MaterialApp sans AppTheme, car
  // google_fonts n'a pas Internet pendant les tests.
  // Une fausse analyse et une fausse session sont toujours fournies :
  // aucun appel réseau réel, aucun accès au stockage du téléphone.
  Future<void> pumpScreen(WidgetTester tester) async {
    tester.view.physicalSize = const Size(390 * 3, 844 * 3);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    picker = FakeCvPicker();
    final fake = fakeCvService();
    api = fake.api;
    final auth = fakeSession();
    authStore = auth.store..token = fakeToken.accessToken;
    await tester.pumpWidget(
      MaterialApp(
        home: CvUploadScreen(
          picker: picker,
          analysisService: fake.service,
          session: auth.session,
        ),
      ),
    );
  }

  /// Vrai si le Navigator principal a encore un écran sous l'écran affiché.
  bool navigatorCanPop(WidgetTester tester) =>
      tester.state<NavigatorState>(find.byType(Navigator).first).canPop();

  Future<void> tapVisible(WidgetTester tester, Finder finder) async {
    await tester.ensureVisible(finder);
    await tester.tap(finder);
    await tester.pump();
  }

  Future<void> choose(WidgetTester tester, PickedCvFile? file) async {
    picker.next = file;
    await tapVisible(tester, find.byKey(CvUploadScreen.pickButtonKey));
  }

  bool analyzeEnabled(WidgetTester tester) =>
      tester
          .widget<FilledButton>(find.byKey(CvUploadScreen.analyzeButtonKey))
          .onPressed !=
      null;

  testWidgets('État initial : consignes, aucun fichier, aucune erreur', (
    tester,
  ) async {
    await pumpScreen(tester);

    expect(find.text('Ajout du CV'), findsOneWidget);
    expect(find.text('Ajoutez votre CV'), findsOneWidget);
    expect(find.text('Choisissez votre CV'), findsOneWidget);
    expect(find.text(CvFileRules.formatsHint), findsOneWidget);
    expect(find.text('Choisir un fichier'), findsOneWidget);
    expect(find.text('Analyser mon CV'), findsOneWidget);
    // Texte d'information « option A », mot pour mot.
    expect(
      find.text(
        'Votre CV est envoyé au serveur SkillMatch pour détecter vos '
        'compétences. Il est lu puis oublié : ni le fichier ni son texte ne '
        'sont conservés.',
      ),
      findsOneWidget,
    );
    // L'ancien texte (« rien n'est envoyé ») a disparu.
    expect(find.textContaining('reste sur votre téléphone'), findsNothing);
    expect(find.textContaining('prochaine version'), findsNothing);
    expect(find.byTooltip('Retirer le fichier'), findsNothing);
    expect(find.byIcon(Icons.error_outline_rounded), findsNothing);
  });

  testWidgets('Sans fichier, le bouton d\'analyse est désactivé', (
    tester,
  ) async {
    await pumpScreen(tester);

    expect(analyzeEnabled(tester), isFalse);
    await tester.ensureVisible(find.byKey(CvUploadScreen.analyzeButtonKey));
    await tester.tap(
      find.byKey(CvUploadScreen.analyzeButtonKey),
      warnIfMissed: false,
    );
    await tester.pumpAndSettle();
    // L'écran Vos compétences ne s'ouvre pas.
    expect(find.text(skillsHeading), findsNothing);
    expect(find.text('Ajoutez votre CV'), findsOneWidget);
  });

  testWidgets('Fichier valide : nom, taille, bouton actif', (tester) async {
    await pumpScreen(tester);
    await choose(tester, validPdf);

    expect(find.text('cv_candidat.pdf'), findsOneWidget);
    expect(find.text('1,2 Mo'), findsOneWidget);
    expect(find.byIcon(Icons.error_outline_rounded), findsNothing);
    expect(analyzeEnabled(tester), isTrue);
  });

  testWidgets('Analyser mon CV ouvre Vos compétences, Retour ramène ici', (
    tester,
  ) async {
    await pumpScreen(tester);
    await choose(tester, validPdf);

    await tapVisible(tester, find.byKey(CvUploadScreen.analyzeButtonKey));
    // pumpAndSettle attend la fin de l'animation de transition.
    await tester.pumpAndSettle();
    expect(find.text(skillsHeading), findsOneWidget);
    expect(find.text('Ajoutez votre CV'), findsNothing);
    // Le fichier choisi a été envoyé une fois, avec son extension.
    expect(api.calls, hasLength(1));
    expect(api.calls.single.extension, 'pdf');
    expect(find.byTooltip('Retirer Flutter'), findsOneWidget);

    await tester.tap(find.byTooltip('Retour'));
    await tester.pumpAndSettle();
    expect(find.text(skillsHeading), findsNothing);
    // Le fichier choisi est toujours là.
    expect(find.text('cv_candidat.pdf'), findsOneWidget);
  });

  testWidgets('« Importer un autre CV » ramène à l\'écran CV', (tester) async {
    await pumpScreen(tester);
    await choose(tester, validPdf);
    await tapVisible(tester, find.byKey(CvUploadScreen.analyzeButtonKey));
    await tester.pumpAndSettle();

    await tester.ensureVisible(find.text('Importer un autre CV'));
    await tester.tap(find.text('Importer un autre CV'));
    await tester.pumpAndSettle();
    expect(find.text(skillsHeading), findsNothing);
    expect(find.text('Ajoutez votre CV'), findsOneWidget);
  });

  testWidgets('Mauvais type : message clair, bouton désactivé', (tester) async {
    await pumpScreen(tester);
    await choose(tester, imageFile);

    expect(find.text(CvFileRules.formatError), findsOneWidget);
    expect(find.text('photo.png'), findsNothing);
    expect(analyzeEnabled(tester), isFalse);
  });

  testWidgets('Fichier trop gros : message clair, bouton désactivé', (
    tester,
  ) async {
    await pumpScreen(tester);
    await choose(tester, hugeFile);

    expect(
      find.text(CvFileRules.tooLargeError(hugeFile.sizeInBytes)),
      findsOneWidget,
    );
    expect(find.textContaining('6 Mo'), findsOneWidget);
    expect(find.text('cv_lourd.pdf'), findsNothing);
    expect(analyzeEnabled(tester), isFalse);
  });

  testWidgets('Retrait du fichier : retour à l\'état initial', (tester) async {
    await pumpScreen(tester);
    await choose(tester, validPdf);
    expect(analyzeEnabled(tester), isTrue);

    await tapVisible(tester, find.byTooltip('Retirer le fichier'));

    expect(find.text('cv_candidat.pdf'), findsNothing);
    expect(find.text('Choisir un fichier'), findsOneWidget);
    expect(analyzeEnabled(tester), isFalse);
  });

  testWidgets('« Changer » remplace le fichier choisi', (tester) async {
    await pumpScreen(tester);
    await choose(tester, validPdf);

    picker.next = validDocx;
    await tapVisible(tester, find.text('Changer'));

    expect(find.text('cv_candidat.pdf'), findsNothing);
    expect(find.text('cv_v2.docx'), findsOneWidget);
    expect(find.text('350 Ko'), findsOneWidget);
    expect(analyzeEnabled(tester), isTrue);
  });

  testWidgets('Un fichier refusé après un bon retire le précédent', (
    tester,
  ) async {
    await pumpScreen(tester);
    await choose(tester, validPdf);

    picker.next = imageFile;
    await tapVisible(tester, find.text('Changer'));

    expect(find.text('cv_candidat.pdf'), findsNothing);
    expect(find.text(CvFileRules.formatError), findsOneWidget);
    expect(analyzeEnabled(tester), isFalse);
  });

  testWidgets('Annuler le sélecteur ne change rien', (tester) async {
    await pumpScreen(tester);
    await choose(tester, null);

    expect(picker.calls, 1);
    expect(find.text('Choisir un fichier'), findsOneWidget);
    expect(find.byIcon(Icons.error_outline_rounded), findsNothing);
    expect(analyzeEnabled(tester), isFalse);
  });

  testWidgets('Sélecteur en panne : message clair', (tester) async {
    await pumpScreen(tester);
    picker.shouldFail = true;
    await tapVisible(tester, find.byKey(CvUploadScreen.pickButtonKey));

    expect(find.text(CvFileRules.pickerError), findsOneWidget);
    expect(analyzeEnabled(tester), isFalse);
  });

  testWidgets('Ouvert seul : bouton Se déconnecter à la place de la flèche', (
    tester,
  ) async {
    // pumpScreen place l'écran en home : il est seul dans la pile, comme
    // après openHomeAfterSignIn (pushAndRemoveUntil).
    await pumpScreen(tester);

    expect(find.byTooltip('Se déconnecter'), findsOneWidget);
    expect(find.byIcon(Icons.logout_rounded), findsOneWidget);
    expect(find.byTooltip('Retour'), findsNothing);
    expect(find.byIcon(Icons.arrow_back_rounded), findsNothing);
    expect(find.text('Ajout du CV'), findsOneWidget);

    // Zone tactile d'au moins 48 × 48 px, comme la flèche.
    final size = tester.getSize(find.byKey(CvUploadScreen.signOutButtonKey));
    expect(size.width, greaterThanOrEqualTo(48));
    expect(size.height, greaterThanOrEqualTo(48));
  });

  testWidgets('Se déconnecter efface le jeton et affiche Bienvenue', (
    tester,
  ) async {
    await pumpScreen(tester);
    expect(authStore.token, isNotNull);

    await tester.tap(find.byTooltip('Se déconnecter'));
    await tester.pumpAndSettle();

    expect(authStore.token, isNull);
    expect(find.byType(WelcomeScreen), findsOneWidget);
    expect(find.text('Ajoutez votre CV'), findsNothing);
    // Pile vidée : le bouton retour du téléphone ne ramène pas à Ajout du CV.
    expect(navigatorCanPop(tester), isFalse);
  });

  testWidgets("Échec de l'effacement : message, on reste sur Ajout du CV", (
    tester,
  ) async {
    await pumpScreen(tester);
    authStore.failOnClear = true;

    await tester.tap(find.byTooltip('Se déconnecter'));
    await tester.pumpAndSettle();

    expect(find.text(AuthFailure.signOut.message), findsOneWidget);
    expect(
      find.text(
        "La déconnexion n'a pas pu se terminer sur cet appareil. Réessayez.",
      ),
      findsOneWidget,
    );
    // Le jeton est toujours là, et le candidat aussi.
    expect(authStore.token, fakeToken.accessToken);
    expect(find.text('Ajoutez votre CV'), findsOneWidget);
    expect(find.byType(WelcomeScreen), findsNothing);
    // Le bouton redevient utilisable pour réessayer.
    final button = tester.widget<IconButton>(
      find.byKey(CvUploadScreen.signOutButtonKey),
    );
    expect(button.onPressed, isNotNull);
  });

  testWidgets('Ouvert par-dessus un écran, la flèche ramène à cet écran', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(390 * 3, 844 * 3);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    final fake = fakeCvService();

    // Écran de départ fictif (exemple) qui ouvre Ajout du CV avec push.
    await tester.pumpWidget(
      MaterialApp(
        home: Builder(
          builder: (context) => Scaffold(
            body: Column(
              children: [
                const Text('Écran précédent (exemple)'),
                TextButton(
                  onPressed: () => Navigator.of(context).push(
                    MaterialPageRoute<void>(
                      builder: (_) => CvUploadScreen(
                        picker: FakeCvPicker(),
                        analysisService: fake.service,
                      ),
                    ),
                  ),
                  child: const Text('Ouvrir'),
                ),
              ],
            ),
          ),
        ),
      ),
    );

    await tester.tap(find.text('Ouvrir'));
    await tester.pumpAndSettle();
    expect(find.text('Ajoutez votre CV'), findsOneWidget);
    // Un écran existe dessous : la flèche s'affiche, pas la déconnexion.
    expect(find.byTooltip('Se déconnecter'), findsNothing);

    await tester.tap(find.byTooltip('Retour'));
    await tester.pumpAndSettle();
    expect(find.text('Ajoutez votre CV'), findsNothing);
    expect(find.text('Écran précédent (exemple)'), findsOneWidget);
  });

  testWidgets('Ajout du CV respecte les règles de contenu', (tester) async {
    await pumpScreen(tester);
    await choose(tester, validPdf);

    // Mots interdits par CLAUDE.md (radicaux partagés, textes affichés et
    // info-bulles, dont « Se déconnecter »).
    expectNoForbiddenWords(tester);
    // Éléments de la maquette volontairement retirés.
    for (final removed in [
      'robot',
      'Sécurité',
      '10 Mo',
      'Dernière étape',
      'Passer pour',
      'pré-remplissons',
      'Déposez',
    ]) {
      expect(find.textContaining(removed), findsNothing, reason: removed);
    }
  });
}
