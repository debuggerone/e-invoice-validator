# NuGet Trusted Publishing package IDs

Use one ID per line for owner `jochenschultz`, repository `debuggerone/e-invoice-validator`, environment `release`. Keep the two workflows separate.

| Workflow | Package selection |
| --- | --- |
| `release.yml` | [33 published libraries](release-current.txt) |
| `release.yml` including future modules | [Paste these 23 entries](release-globs.txt) to fit the 1,000-character field |
| `release.yml` planning | [52 proposed additions](release-planned.txt) or [combined list of 85](release-with-planned.txt) |
| `diagnostics.yml` | [Standalone MIT package](diagnostics.txt) |

The planned list includes optional KoSIT compatibility, repair and the next 50 country modules. These names are proposals for advance configuration. They do not reserve names on NuGet.org, grant rights over existing packages or change the release inventory. The 85-ID list is an inventory. It exceeds the policy field limit. To authorize these planned modules use [release-globs.txt](release-globs.txt). It combines 22 exact names with `EInvoice.Countries.*`, covering every current and future package under that prefix, including nested IDs. Keep the diagnostics workflow separate. See [NuGet glob patterns](https://learn.microsoft.com/en-us/nuget/nuget-org/scoped-api-keys#use-glob-patterns). Shared regional routes continue to ship inside EInvoice.Erp until a distinct country package provides its own functionality.

A package must enter the release manifest, pass dependency and compatibility checks and be explicitly selected for a release before publication. Use the exact current IDs for a policy limited to published modules.


## Proposed country modules

The first nine reuse registered participant schemes or the SWIFT IBAN registry. The next fourteen share XOF or XAF settlement rules. The final group needs individual registration or tax identifier mappings. A country ticket describes cross-border billing and does not imply fiscal clearance.

| Issue | Priority | Market | Proposed ID |
| --- | --- | --- | --- |
| [#666](https://github.com/debuggerone/e-invoice-validator/issues/666) | P1 | Nigeria (NG) | `EInvoice.Countries.Nigeria` |
| [#667](https://github.com/debuggerone/e-invoice-validator/issues/667) | P1 | United States (US) | `EInvoice.Countries.UnitedStates` |
| [#668](https://github.com/debuggerone/e-invoice-validator/issues/668) | P1 | Taiwan (TW) | `EInvoice.Countries.Taiwan` |
| [#669](https://github.com/debuggerone/e-invoice-validator/issues/669) | P1 | Burundi (BI) | `EInvoice.Countries.Burundi` |
| [#670](https://github.com/debuggerone/e-invoice-validator/issues/670) | P1 | Libya (LY) | `EInvoice.Countries.Libya` |
| [#671](https://github.com/debuggerone/e-invoice-validator/issues/671) | P1 | Somalia (SO) | `EInvoice.Countries.Somalia` |
| [#672](https://github.com/debuggerone/e-invoice-validator/issues/672) | P1 | São Tomé and Príncipe (ST) | `EInvoice.Countries.SaoTomeAndPrincipe` |
| [#673](https://github.com/debuggerone/e-invoice-validator/issues/673) | P1 | Timor-Leste (TL) | `EInvoice.Countries.TimorLeste` |
| [#674](https://github.com/debuggerone/e-invoice-validator/issues/674) | P1 | Yemen (YE) | `EInvoice.Countries.Yemen` |
| [#675](https://github.com/debuggerone/e-invoice-validator/issues/675) | P2 | Benin (BJ) | `EInvoice.Countries.Benin` |
| [#676](https://github.com/debuggerone/e-invoice-validator/issues/676) | P2 | Burkina Faso (BF) | `EInvoice.Countries.BurkinaFaso` |
| [#677](https://github.com/debuggerone/e-invoice-validator/issues/677) | P2 | Côte d’Ivoire (CI) | `EInvoice.Countries.IvoryCoast` |
| [#678](https://github.com/debuggerone/e-invoice-validator/issues/678) | P2 | Guinea-Bissau (GW) | `EInvoice.Countries.GuineaBissau` |
| [#679](https://github.com/debuggerone/e-invoice-validator/issues/679) | P2 | Mali (ML) | `EInvoice.Countries.Mali` |
| [#680](https://github.com/debuggerone/e-invoice-validator/issues/680) | P2 | Niger (NE) | `EInvoice.Countries.Niger` |
| [#681](https://github.com/debuggerone/e-invoice-validator/issues/681) | P2 | Senegal (SN) | `EInvoice.Countries.Senegal` |
| [#682](https://github.com/debuggerone/e-invoice-validator/issues/682) | P2 | Togo (TG) | `EInvoice.Countries.Togo` |
| [#683](https://github.com/debuggerone/e-invoice-validator/issues/683) | P2 | Cameroon (CM) | `EInvoice.Countries.Cameroon` |
| [#684](https://github.com/debuggerone/e-invoice-validator/issues/684) | P2 | Central African Republic (CF) | `EInvoice.Countries.CentralAfricanRepublic` |
| [#685](https://github.com/debuggerone/e-invoice-validator/issues/685) | P2 | Chad (TD) | `EInvoice.Countries.Chad` |
| [#686](https://github.com/debuggerone/e-invoice-validator/issues/686) | P2 | Republic of the Congo (CG) | `EInvoice.Countries.RepublicOfTheCongo` |
| [#687](https://github.com/debuggerone/e-invoice-validator/issues/687) | P2 | Equatorial Guinea (GQ) | `EInvoice.Countries.EquatorialGuinea` |
| [#688](https://github.com/debuggerone/e-invoice-validator/issues/688) | P2 | Gabon (GA) | `EInvoice.Countries.Gabon` |
| [#689](https://github.com/debuggerone/e-invoice-validator/issues/689) | P3 | Canada (CA) | `EInvoice.Countries.Canada` |
| [#690](https://github.com/debuggerone/e-invoice-validator/issues/690) | P3 | Mexico (MX) | `EInvoice.Countries.Mexico` |
| [#691](https://github.com/debuggerone/e-invoice-validator/issues/691) | P3 | Argentina (AR) | `EInvoice.Countries.Argentina` |
| [#692](https://github.com/debuggerone/e-invoice-validator/issues/692) | P3 | Chile (CL) | `EInvoice.Countries.Chile` |
| [#693](https://github.com/debuggerone/e-invoice-validator/issues/693) | P3 | Colombia (CO) | `EInvoice.Countries.Colombia` |
| [#694](https://github.com/debuggerone/e-invoice-validator/issues/694) | P3 | Peru (PE) | `EInvoice.Countries.Peru` |
| [#695](https://github.com/debuggerone/e-invoice-validator/issues/695) | P3 | Uruguay (UY) | `EInvoice.Countries.Uruguay` |
| [#696](https://github.com/debuggerone/e-invoice-validator/issues/696) | P3 | Ecuador (EC) | `EInvoice.Countries.Ecuador` |
| [#697](https://github.com/debuggerone/e-invoice-validator/issues/697) | P3 | South Africa (ZA) | `EInvoice.Countries.SouthAfrica` |
| [#698](https://github.com/debuggerone/e-invoice-validator/issues/698) | P3 | Kenya (KE) | `EInvoice.Countries.Kenya` |
| [#699](https://github.com/debuggerone/e-invoice-validator/issues/699) | P3 | Uganda (UG) | `EInvoice.Countries.Uganda` |
| [#700](https://github.com/debuggerone/e-invoice-validator/issues/700) | P3 | Tanzania (TZ) | `EInvoice.Countries.Tanzania` |
| [#701](https://github.com/debuggerone/e-invoice-validator/issues/701) | P3 | Rwanda (RW) | `EInvoice.Countries.Rwanda` |
| [#702](https://github.com/debuggerone/e-invoice-validator/issues/702) | P3 | Ghana (GH) | `EInvoice.Countries.Ghana` |
| [#703](https://github.com/debuggerone/e-invoice-validator/issues/703) | P3 | Morocco (MA) | `EInvoice.Countries.Morocco` |
| [#704](https://github.com/debuggerone/e-invoice-validator/issues/704) | P3 | Algeria (DZ) | `EInvoice.Countries.Algeria` |
| [#705](https://github.com/debuggerone/e-invoice-validator/issues/705) | P3 | Ethiopia (ET) | `EInvoice.Countries.Ethiopia` |
| [#706](https://github.com/debuggerone/e-invoice-validator/issues/706) | P3 | India (IN) | `EInvoice.Countries.India` |
| [#707](https://github.com/debuggerone/e-invoice-validator/issues/707) | P3 | China (CN) | `EInvoice.Countries.China` |
| [#708](https://github.com/debuggerone/e-invoice-validator/issues/708) | P3 | South Korea (KR) | `EInvoice.Countries.SouthKorea` |
| [#709](https://github.com/debuggerone/e-invoice-validator/issues/709) | P3 | Indonesia (ID) | `EInvoice.Countries.Indonesia` |
| [#710](https://github.com/debuggerone/e-invoice-validator/issues/710) | P3 | Thailand (TH) | `EInvoice.Countries.Thailand` |
| [#711](https://github.com/debuggerone/e-invoice-validator/issues/711) | P3 | Vietnam (VN) | `EInvoice.Countries.Vietnam` |
| [#712](https://github.com/debuggerone/e-invoice-validator/issues/712) | P3 | Philippines (PH) | `EInvoice.Countries.Philippines` |
| [#713](https://github.com/debuggerone/e-invoice-validator/issues/713) | P3 | Bangladesh (BD) | `EInvoice.Countries.Bangladesh` |
| [#714](https://github.com/debuggerone/e-invoice-validator/issues/714) | P3 | Sri Lanka (LK) | `EInvoice.Countries.SriLanka` |
| [#715](https://github.com/debuggerone/e-invoice-validator/issues/715) | P3 | Nepal (NP) | `EInvoice.Countries.Nepal` |
