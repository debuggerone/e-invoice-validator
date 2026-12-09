# Peppol 3.0.22: Konflikte bei positiven Regelkontexten

Diese Beobachtungen beziehen sich auf die im Peppol-Source-Lock gepinnten CEN- und Peppol-Schematronquellen. Sie ersetzen keinen nativen Replay und markieren keine Regel als bestanden.

* `PEPPOL-COMMON-R046` wählt ausschließlich `cbc:EndpointID[@schemeID = '9907']`. Der CEN-Selektor `BR-CL-25` lässt `9907` für Endpunkte nicht zu. Deshalb kann dieser aktivierte Kontext nicht gleichzeitig einen fehlerfreien CEN- und Peppol-Lauf ergeben. Ein positiver Test kann die Regel nur isoliert oder ohne aktivierten Kontext behandeln; das aktivierte Dokument bleibt als Kandidat erhalten.
* `DE-R-026` wird bei deutschen Parteien und Code `384` aktiviert. Für `CreditNoteTypeCode` untersagen sowohl `BR-CL-01` als auch `PEPPOL-EN16931-P0101` diesen Code im Billing-Profil (letztere Regel erlaubt `381 396 81 83 532`). Ein aktivierter, gleichzeitig fehlerfreier CreditNote-Positivfall ist damit in diesem Profil nicht möglich. Der entsprechende Invoice-Kontext ist gesondert möglich.
* `PEPPOL-COMMON-R057` erlaubt neben EndpointID auch `cac:PartyIdentification/cbc:ID`; die synthetischen Kandidaten nutzen diesen Selektor, um den davon unabhängigen Fehler der Peppol-Endpunkt-Codeliste zu vermeiden.
