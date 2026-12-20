# Betrieb, Updates und Langzeitpflege

[Technische Referenz auf Englisch](lts.md) · [Paket- und Plattformmatrix](release-evidence.md) · [Schnittstellen](api-compatibility.md)

**Aktueller Stand.** Mit Veröffentlichung von 1.0.0 gilt ausschließlich für die 17 ursprünglichen NuGet-Pakete der Linie 1.0.x die [60-monatige LTS-Zusage](lts-1.0.md) vom 15. Dezember 2026 bis einschließlich 14. Dezember 2031 (UTC). debuggerone übernimmt allein Pflege, Kosten, Regelupdates und Sicherheitsfristen. Bei Abwesenheit organisiert der Maintainer die Vertretung. Serverbetrieb und garantierte Leistungswerte sind ausgenommen. GitHub signiert die Herkunftsnachweise. Unabhängige Sicherheitsprüfungen sind freiwillig und keine Voraussetzung für eine stabile Version oder LTS. Wer mitprüfen möchte, findet in [#103](https://github.com/debuggerone/e-invoice-validator/issues/103) Hinweise zum Vorgehen.

Die [Freigabe von 1.3.0](https://github.com/debuggerone/e-invoice-validator/issues/126#issuecomment-7763535636) umfasst 35 NuGet-Bibliotheken und das Docker-Image zur Selbstinstallation. Diese Feature-Veröffentlichung erweitert die bestehende LTS-Zusage nicht und begründet keine neue LTS-Laufzeit. Eine Serverbereitstellung ist nicht freigegeben.

## Einbindung und Fehlerbehandlung

Für XML-Prüfungen genügt `EInvoice.Validation`. Das Paket bindet die Prüfverträge, die Engine und Schematron ein. Für Rechnungserzeugung und Konvertierung bietet sich `EInvoice.Validator.SDK` an. Bei lokalen Anwendungen die Programmversion und die Regelversion getrennt festlegen. Ein Beispiel für eine feste Paketversion ist `dotnet add package EInvoice.Validation --version 1.0.0`.

Ältere Anwendungen können die lokale HTTP-API verwenden. Das bestehende System übermittelt [JSON v1](../schemas/invoice-input-v1.schema.json) an `POST /v1/invoices/issue-xml`. Die Antwort erst nach erfolgreichem HTTP-Status als Rechnung übernehmen. Fehlende Pflichtangaben im Ursprungssystem ergänzen. Unbekannte Eingabefelder und ungenaue Beträge vor dem erneuten Versand korrigieren. Siehe [API-Vertrag](openapi-erp-v1.yaml) und [Beispiele](erp-json-integration.md).

Bei CLI-Validierung bedeutet 0 erfolgreich, 2 fachlich abgelehnt, 3 technisch unvollständig und 64 fehlerhafter Aufruf. Regel-ID, Schweregrad, XML-Pfad, Prüfstatus und Paket-Hash zur Diagnose sichern. Unvollständige Prüfungen sperren die automatische Freigabe. Keine Rechnungsinhalte oder Zugangsdaten in öffentliche Protokolle übernehmen.

## Pflegeplan

| Intervall | Aufgabe und Nachweis |
| --- | --- |
| Sofort | Bereitschaft ordnet Meldungen ein und dokumentiert Eingang, betroffene Versionen und Frist. Bei kritischen Meldungen nach einer Stunde ohne Rückmeldung einen zweiten Meldeweg nutzen. |
| Täglich | Private Meldungen, Abhängigkeitswarnungen, CI-Fehler und Fristen prüfen und zuweisen. |
| Wöchentlich | Offizielle Regelquellen, FeRD-Mails, manuelle Downloads und Codelisten prüfen. Version, Stichtag, Rechte, Hash und betroffene Profile festhalten. |
| Monatlich | Paketwechsel, Regressionen und Rückportierungen aller aktiven Linien prüfen. Erforderliche Patches mit Änderungsbericht veröffentlichen. |
| Vierteljährlich | Offline-Wiederherstellung, Rückwechsel, Sicherheitsübung und 24-Stunden-Dauertest durchführen. Laufzeiten, Zertifikate, Zugänge und Übersetzungen prüfen. |
| Jährlich und vor jeder LTS-Zusage | Personal, Vertretung, Budget, Lizenzen, Prüfumfang und Archivierung bestätigen. |
| Bei jeder Änderung an Regeln oder Releases | Ergebnisse vergleichen, CI für den exakten Commit ausführen, Signaturen, Installationsweg und Rückwechsel prüfen. Entscheidung archivieren. |

Bei Sicherheitsmeldungen und gesetzlichen Stichtagen sofort handeln. Ab LTS-Benennung gelten ab dem frühesten Eingang oder Eigenfund bis zur bereitgestellten und überprüften Korrektur oder wirksamen Abhilfe maximal **72 Stunden bei kritisch, 14 Tage bei hoch, 30 Tage bei mittel und 90 Tage bei niedrig**. Wochenenden zählen mit. Bei drohender Verzögerung sofort, spätestens nach der halben Frist ohne Abhilfe eskalieren. Bei Einzelbetreuung prüft der Maintainer die Maßnahme anhand dokumentierter Regressionstests. Meldungen [vertraulich einreichen](../SECURITY.md).

## Migration und Wiederherstellung

Vor dem Wechsel Programm, Laufzeit, Regelpaket, Konfiguration und Hashes sichern. Zuerst die Paketgruppe aktualisieren, dieselben Belege mit unveränderten Regeln prüfen und alte sowie neu kompilierte Anwendungen ausführen. Regeln anschließend getrennt wechseln. Unterschiede bei Befunden und Schweregraden klären. Bei Fehlern die letzte zulässige Kombination wiederherstellen und erneut prüfen. Ist die frühere Fassung gesperrt oder abgelaufen, die betroffenen Vorgänge zurückhalten.

Für stabile Schnittstellen erfordern inkompatible Änderungen eine neue Hauptversion. Abkündigungen mindestens zwölf Monate und zwei Nebenversionen vor Entfernung veröffentlichen. Ersatz und Migrationsbeispiel bereitstellen. Für Laufzeitwechsel spätestens sechs Monate vor Supportende einen getesteten Nachfolger anbieten.

## Freigabe und Laufzeit

Jedes Modul benötigt Nachweise für seine Abhängigkeiten, Profile und Plattformen. Der Maintainer dokumentiert Umfang, Entscheidung, Prüfergebnisse, verbleibende Risiken und Ausnahmen. Unabhängige Prüfung und Zertifizierung dürfen durch Ausnahmen nicht vorgetäuscht werden. Eine Peppol-Betreiberzulassung ist separat erforderlich. Kundenreferenzen sind freiwillig.

Eine ausdrücklich benannte LTS-Linie erhält sicherheitsrelevante und kritische Korrekturen sowie notwendige gesetzliche Aktualisierungen einschließlich technischer Rückportierungen für 60 Kalendermonate ab dem veröffentlichten Starttag um 00:00 UTC. Ende ist der entsprechende Kalendertag 60 Monate später um 00:00 UTC, ersatzweise der letzte Monatstag. Patches verlängern die Frist nicht. Das Ende zwölf, sechs und drei Monate vorher ankündigen. Historische Regeln nur im erlaubten Lizenzumfang archivieren. Die [englische Fassung](lts.md) ist bei technischen Abweichungen maßgeblich.

## Paketgrenzen und Architektur

Jedes Paket hat einen eigenen öffentlichen Vertrag. Mit 1.3.0 werden die [35 NuGet-Bibliotheken](nuget/release-current.txt) als koordinierter Paketsatz gemeinsam versioniert. Die LTS-Zusage bleibt auf die ursprünglichen 17 Bibliotheken der Linie 1.0.x beschränkt. Die MIT-lizenzierte Bibliothek [EInvoice.Diagnostics](../diagnostics/README.md) wird unabhängig versioniert und veröffentlicht. Die [Abhängigkeiten](architecture.md#v060-package-boundaries) beschreiben die direkt benötigten Module. Ein Wechsel einer öffentlich sichtbaren Abhängigkeit kann auch den Vertrag des aufrufenden Moduls ändern. Getrennte Veröffentlichung setzt geprüfte minimale und aktuelle Paketkombinationen voraus.

| Einsatz | Einstieg | Betrieb |
| --- | --- | --- |
| XML lesen und schreiben | `EInvoice.Formats.Xml` | UBL und CII mit gemeinsamem Rechnungsmodell |
| XSD allein | `EInvoice.Validation.Engine` | Schemakonformität separat ausweisen |
| XSD und Schematron | `EInvoice.Validation` | Vertrauenswürdige Regelpakete lokal bereitstellen |
| JSON aus dem ERP | `EInvoice.Erp` | Beträge erhalten, Neuberechnung ausdrücklich auswählen |
| Hybridrechnung | `EInvoice.Pdf` | Werkzeuge, Schriften und PDF/A-Prüfung gesondert bereitstellen |
| Frankreich | `EInvoice.Countries.France` | [Rechnung, Status und Meldung](france-lts.md#deutsch) getrennt prüfen |

Für lokales Prüfen sind nach der Einrichtung weder Cloudzugriff noch ein Lizenzserver erforderlich. Bei der HTTP-API die Prüfung im isolierten Worker ausführen, Regelverzeichnis schreibgeschützt einbinden, Zugangsschlüssel außerhalb des Quellcodes halten und den Zugriff beschränken. Die [Betriebsanleitung](hardened-compose.md) beschreibt die Voraussetzungen.

## Nachweise und Entscheidungsweg

Für jede Kombination aus Paket, Regelversion und Plattform sind positive und negative Beispiele, offizielle Tests, verfügbare Referenzvergleiche und Messwerte festzuhalten. Die [Nachweismatrix](release-evidence.md) unterscheidet vollständige Beobachtungen, eingeschränkte Ergebnisse, nicht erreichbare Regeln und fachlich nicht anwendbare Fälle. Fehlende Vergleichsmöglichkeiten mit Ursache und Restrisiko dokumentieren. Eine bestandene Wiederholung mit der eigenen Engine belegt keine unabhängige Übereinstimmung.

Vor Freigabe den vollständigen CI-Lauf dem Commit zuordnen und reproduzierbare Paketinhalte, Signaturen, Prüfsummen, Softwarestückliste, Lizenzen und Wiederherstellung kontrollieren. Die [Freigabeentscheidung](release.md#stable-decision-and-candidate-notes) enthält den exakten Build und die zugelassenen Vertriebswege. Nachweise für die gesamte Laufzeit archivieren. Bei einer Abweichung zwischen Sprachfassungen die englische Referenz heranziehen und beide Fassungen gemeinsam korrigieren.
