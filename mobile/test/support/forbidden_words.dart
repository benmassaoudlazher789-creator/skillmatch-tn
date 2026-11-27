import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

// Mots interdits par CLAUDE.md, partagés par tous les tests.
//
// Pourquoi des radicaux plutôt que des mots entiers ? « vérifié » ne
// détecte ni « vérifiée », ni « vérification », ni « Vérifié » en début de
// phrase. Un radical couvre toutes les formes (accords, majuscules, mots de
// la même famille) avec une seule entrée.
//
// Limite connue : « defi » détecte aussi des mots permis comme « défiler »
// ou « définir ». Aucun texte affiché n'en contient aujourd'hui ; si cela
// arrive, il faudra reformuler ou prévoir une exception.

/// Radicaux interdits, en minuscules et sans accents.
const forbiddenStems = [
  'prouv',
  'certifi',
  'verifi',
  'chiffr',
  'defi',
  'robot',
  'passeport',
];

/// Lettres accentuées ramenées à leur forme simple, pour que « Vérifié »
/// et « verifie » soient comparés de la même façon.
const _accents = {
  'à': 'a',
  'â': 'a',
  'ä': 'a',
  'é': 'e',
  'è': 'e',
  'ê': 'e',
  'ë': 'e',
  'î': 'i',
  'ï': 'i',
  'ô': 'o',
  'ö': 'o',
  'ù': 'u',
  'û': 'u',
  'ü': 'u',
  'ç': 'c',
};

/// Met le texte en minuscules et retire les accents.
String _normalize(String text) {
  final buffer = StringBuffer();
  for (final char in text.toLowerCase().split('')) {
    buffer.write(_accents[char] ?? char);
  }
  return buffer.toString();
}

/// Radicaux interdits présents dans [text] (liste vide si aucun).
List<String> forbiddenStemsIn(String text) {
  final normalized = _normalize(text);
  return [
    for (final stem in forbiddenStems)
      if (normalized.contains(stem)) stem,
  ];
}

/// Vérifie qu'aucun texte affiché ni aucune info-bulle ne contient un
/// radical interdit.
///
/// RichText couvre tous les Text (Text construit un RichText) et les
/// textes enrichis. skipOffstage: false lit aussi les écrans cachés sous
/// l'écran affiché : eux non plus ne doivent rien contenir d'interdit.
void expectNoForbiddenWords(WidgetTester tester) {
  final texts = [
    for (final widget in tester.widgetList<RichText>(
      find.byType(RichText, skipOffstage: false),
    ))
      widget.text.toPlainText(),
    // Les info-bulles ne sont lues qu'au survol ou par le lecteur d'écran :
    // elles ne sont pas encore des Text, on les lit donc à part.
    for (final tooltip in tester.widgetList<Tooltip>(
      find.byType(Tooltip, skipOffstage: false),
    ))
      tooltip.message ?? tooltip.richMessage?.toPlainText() ?? '',
  ];

  for (final text in texts) {
    expect(forbiddenStemsIn(text), isEmpty, reason: 'Texte : « $text »');
  }
}
