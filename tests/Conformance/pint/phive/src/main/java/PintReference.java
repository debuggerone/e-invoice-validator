import java.io.File;
import java.util.Locale;
import javax.xml.parsers.DocumentBuilderFactory;
import com.helger.phive.api.execute.ValidationExecutionManager;
import com.helger.phive.api.executorset.ValidationExecutorSetRegistry;
import com.helger.phive.peppol.pint.PeppolValidationPint;
import com.helger.phive.peppol.pint.PeppolValidationPintJP;
import com.helger.phive.peppol.pint.PeppolValidationPintAUNZ;
import com.helger.phive.peppol.pint.PeppolValidationPintMY;
import com.helger.phive.peppol.pint.PeppolValidationPintSG;
import com.helger.phive.peppol.pint.PeppolValidationPintAE;
import com.helger.phive.peppol.pint.PeppolValidationPintOM;
import com.helger.phive.xml.source.IValidationSourceXML;
import com.helger.phive.xml.source.ValidationSourceXML;

/** Runs an independently maintained phive profile against a PINT document. */
public final class PintReference {
  public static void main(String[] args) throws Exception {
    if (args.length != 2) throw new IllegalArgumentException("Expected profile and document path");
    var id = switch (args[0]) {
      case "jp-invoice" -> PeppolValidationPintJP.VID_OPENPEPPOL_JP_PINT_INVOICE_1_1_3;
      case "jp-creditnote" -> PeppolValidationPintJP.VID_OPENPEPPOL_JP_PINT_CREDIT_NOTE_1_1_3;
      case "aunz-invoice" -> PeppolValidationPintAUNZ.VID_OPENPEPPOL_AUNZ_PINT_UBL_INVOICE_1_1_3;
      case "aunz-creditnote" -> PeppolValidationPintAUNZ.VID_OPENPEPPOL_AUNZ_PINT_UBL_CREDIT_NOTE_1_1_3;
      case "my-invoice" -> PeppolValidationPintMY.VID_OPENPEPPOL_MY_PINT_UBL_INVOICE_1_3_1;
      case "my-creditnote" -> PeppolValidationPintMY.VID_OPENPEPPOL_MY_PINT_UBL_CREDIT_NOTE_1_3_1;
      case "sg-invoice" -> PeppolValidationPintSG.VID_OPENPEPPOL_SG_PINT_UBL_INVOICE_1_4_1;
      case "sg-creditnote" -> PeppolValidationPintSG.VID_OPENPEPPOL_SG_PINT_UBL_CREDIT_NOTE_1_4_1;
      case "ae-invoice" -> PeppolValidationPintAE.VID_OPENPEPPOL_AE_PINT_INVOICE_2026_11;
      case "ae-creditnote" -> PeppolValidationPintAE.VID_OPENPEPPOL_AE_PINT_CREDIT_NOTE_2026_11;
      case "om-invoice" -> PeppolValidationPintOM.VID_OPENPEPPOL_OM_PINT_INVOICE_1_0_1;
      case "om-creditnote" -> PeppolValidationPintOM.VID_OPENPEPPOL_OM_PINT_CREDIT_NOTE_1_0_1;
      case "ae-sb-invoice" -> PeppolValidationPintAE.VID_OPENPEPPOL_AE_PINT_SB_INVOICE_2026_11;
      case "ae-sb-creditnote" -> PeppolValidationPintAE.VID_OPENPEPPOL_AE_PINT_SB_CREDIT_NOTE_2026_11;
      case "om-sb-invoice" -> PeppolValidationPintOM.VID_OPENPEPPOL_OM_PINT_SB_INVOICE_1_0_1;
      case "om-sb-creditnote" -> PeppolValidationPintOM.VID_OPENPEPPOL_OM_PINT_SB_CREDIT_NOTE_1_0_1;
      default -> throw new IllegalArgumentException("Unsupported PINT profile");
    };
    var factory = DocumentBuilderFactory.newInstance();
    factory.setNamespaceAware(true);
    factory.setFeature("http://apache.org/xml/features/disallow-doctype-decl", true);
    factory.setFeature("http://xml.org/sax/features/external-general-entities", false);
    factory.setFeature("http://xml.org/sax/features/external-parameter-entities", false);
    var document = factory.newDocumentBuilder().parse(new File(args[1]));
    var registry = new ValidationExecutorSetRegistry<IValidationSourceXML>();
    PeppolValidationPint.initPeppolPint(registry);
    var ves = registry.getOfID(id);
    if (ves == null) throw new IllegalStateException("Missing PINT validation profile");
    var validation = ValidationExecutionManager.executeValidation(ves, ValidationSourceXML.create(null, document));
    boolean valid = validation.containsNoError();
    if (!valid) for (var error : validation.getAllErrors()) System.err.println(error.getAsString(Locale.ENGLISH));
    System.out.println("PHIVE_DECISION=" + (valid ? "valid" : "invalid"));
  }
}
