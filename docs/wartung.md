# Betrieb, Updates und Langzeitpflege

[Technische Referenz auf Englisch](lts.md) · [Paket- und Plattformmatrix](release-evidence.md) · [Schnittstellen](api-compatibility.md)

**Aktueller Stand.** Für 0.x erhält der jeweils neueste Release Korrekturen. Derzeit hat kein Paket eine laufende LTS-Frist. Die Matrix führt alle 17 Pakete als Kandidaten. Der Abschluss einer unabhängigen Prüfung nach [#103](https://github.com/debuggerone/e-invoice-validator/issues/103) steht aus.

## Einbindung und Fehlerbehandlung

Für XML-Prüfungen genügt `EInvoice.Validation`. Das Paket bindet die Prüfverträge, die Engine und Schematron ein. Für Rechnungserzeugung und Konvertierung bietet sich `EInvoice.Validator.SDK` an. Bei lokalen Anwendungen die Programmversion und die Regelversion getrennt festlegen. Ein Beispiel für eine feste Paketversion ist `dotnet add package EInvoice.Validation --version 0.6.1`.

Ältere Anwendungen können die lokale HTTP-API verwenden. Das bestehende System übermittelt [JSON v1](../schemas/invoice-input-v1.schema.json) an `POST /v1/invoices/issue-xml`. Die Antwort erst nach erfolgreichem HTTP-Status als Rechnung übernehmen. Fehlende Pflichtangaben im Ursprungssystem ergänzen. Unbekannte Eingabefelder und ungenaue Beträge vor dem erneuten Versand korrigieren. Siehe [API-Vertrag](openapi-erp-v1.yaml) und [Beispiele](erp-json-integration.md).

Bei CLI-Validierung bedeutet 0 erfolgreich, 2 fachlich abgelehnt, 3 technisch unvollständig und 64 fehlerhafter Aufruf. Regel-ID, Schweregrad, XML-Pfad, Prüfstatus und Paket-Hash zur Diagnose sichern. Unvollständige Prüfungen sperren die automatische Freigabe. Keine Rechnungsinhalte oder Zugangsdaten in öffentliche Protokolle übernehmen.

## Pflegeplan

| Intervall | Aufgabe und Nachweis |
| --- | --- |
| Sofort | Bereitschaft ordnet Meldungen ein und dokumentiert Eingang, betroffene Versionen und Frist. Bei kritischen Meldungen nach einer Stunde ohne Rückmeldung Vertretung alarmieren. |
| Täglich | Private Meldungen, Abhängigkeitswarnungen, CI-Fehler und Fristen prüfen und zuweisen. |
| Wöchentlich | Offizielle Regelquellen, FeRD-Mails, manuelle Downloads und Codelisten prüfen. Version, Stichtag, Rechte, Hash und betroffene Profile festhalten. |
| Monatlich | Paketwechsel, Regressionen und Rückportierungen aller aktiven Linien prüfen. Erforderliche Patches mit Änderungsbericht veröffentlichen. |
| Vierteljährlich | Offline-Wiederherstellung, Rückwechsel, Sicherheitsübung und 24-Stunden-Dauertest durchführen. Laufzeiten, Zertifikate, Zugänge und Übersetzungen prüfen. |
| Jährlich und vor jeder LTS-Zusage | Personal, Vertretung, Budget, Lizenzen, Prüfumfang und Archivierung bestätigen. |
| Bei jeder Änderung an Regeln oder Releases | Ergebnisse vergleichen, CI für den exakten Commit ausführen, Signaturen, Installationsweg und Rückwechsel prüfen. Entscheidung archivieren. |

Bei Sicherheitsmeldungen und gesetzlichen Stichtagen sofort handeln. Ab LTS-Benennung gelten ab dem frühesten Eingang oder Eigenfund bis zur bereitgestellten und überprüften Korrektur oder wirksamen Abhilfe maximal **72 Stunden bei kritisch, 14 Tage bei hoch, 30 Tage bei mittel und 90 Tage bei niedrig**. Wochenenden zählen mit. Bei drohender Verzögerung sofort, spätestens nach der halben Frist ohne Abhilfe eskalieren. Zweite Person prüft die Maßnahme. Meldungen [vertraulich einreichen](../SECURITY.md).

## Migration und Wiederherstellung

Vor dem Wechsel Programm, Laufzeit, Regelpaket, Konfiguration und Hashes sichern. Zuerst die Paketgruppe aktualisieren, dieselben Belege mit unveränderten Regeln prüfen und alte sowie neu kompilierte Anwendungen ausführen. Regeln anschließend getrennt wechseln. Unterschiede bei Befunden und Schweregraden klären. Bei Fehlern die letzte zulässige Kombination wiederherstellen und erneut prüfen. Ist die frühere Fassung gesperrt oder abgelaufen, die betroffenen Vorgänge zurückhalten.

Für stabile Schnittstellen erfordern inkompatible Änderungen eine neue Hauptversion. Abkündigungen mindestens zwölf Monate und zwei Nebenversionen vor Entfernung veröffentlichen. Ersatz und Migrationsbeispiel bereitstellen. Für Laufzeitwechsel spätestens sechs Monate vor Supportende einen getesteten Nachfolger anbieten.

## Freigabe und Laufzeit

Jedes Modul benötigt Nachweise für seine Abhängigkeiten, Profile und Plattformen. Der Maintainer dokumentiert Umfang, Entscheidung, Prüfergebnisse, verbleibende Risiken und Ausnahmen. Unabhängige Prüfung und Zertifizierung dürfen durch Ausnahmen nicht vorgetäuscht werden. Eine Peppol-Betreiberzulassung ist separat erforderlich. Kundenreferenzen sind freiwillig.

Eine ausdrücklich benannte LTS-Linie erhält sicherheitsrelevante und kritische Korrekturen sowie notwendige gesetzliche Aktualisierungen einschließlich technischer Rückportierungen für 60 Kalendermonate ab dem veröffentlichten Starttag um 00:00 UTC. Ende ist der entsprechende Kalendertag 60 Monate später um 00:00 UTC, ersatzweise der letzte Monatstag. Patches verlängern die Frist nicht. Das Ende zwölf, sechs und drei Monate vorher ankündigen. Historische Regeln nur im erlaubten Lizenzumfang archivieren. Die [englische Fassung](lts.md) ist bei technischen Abweichungen maßgeblich.
