import java.io.BufferedReader;
import java.io.File;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import javax.xml.parsers.DocumentBuilderFactory;
import com.helger.phive.api.execute.ValidationExecutionManager;
import com.helger.phive.api.executorset.ValidationExecutorSetRegistry;
import com.helger.phive.en16931.EN16931Validation;
import com.helger.phive.xml.source.IValidationSourceXML;
import com.helger.phive.xml.source.ValidationSourceXML;
import com.helger.phive.xrechnung.XRechnungValidation;

/** Validates through one registry; --persistent reads a path on each standard-input line. */
public final class PhiveBenchmark {
  private static boolean validate(String path, ValidationExecutorSetRegistry<IValidationSourceXML> registry) throws Exception {
    var factory = DocumentBuilderFactory.newInstance();
    factory.setNamespaceAware(true);
    factory.setFeature("http://apache.org/xml/features/disallow-doctype-decl", true);
    factory.setFeature("http://xml.org/sax/features/external-general-entities", false);
    factory.setFeature("http://xml.org/sax/features/external-parameter-entities", false);
    var document = factory.newDocumentBuilder().parse(new File(path));
    var id = switch (document.getDocumentElement().getLocalName()) {
      case "Invoice" -> XRechnungValidation.VID_XRECHNUNG_UBL_INVOICE_302;
      case "CreditNote" -> XRechnungValidation.VID_XRECHNUNG_UBL_CREDITNOTE_302;
      case "CrossIndustryInvoice" -> XRechnungValidation.VID_XRECHNUNG_CII_302;
      default -> throw new IllegalArgumentException("Unsupported root");
    };
    var ves = registry.getOfID(id);
    if (ves == null) throw new IllegalStateException("Missing XRechnung VES");
    return ValidationExecutionManager.executeValidation(ves, ValidationSourceXML.create(null, document)).containsNoError();
  }
  public static void main(String[] args) throws Exception {
    if (args.length != 1) throw new IllegalArgumentException("Expected XML path or --persistent");
    long start = System.nanoTime();
    var registry = new ValidationExecutorSetRegistry<IValidationSourceXML>();
    EN16931Validation.initEN16931(registry);
    XRechnungValidation.initXRechnung(registry);
    if (!args[0].equals("--persistent")) {
      System.out.println("PHIVE_DECISION=" + (validate(args[0], registry) ? "valid" : "invalid"));
      return;
    }
    System.out.println("PHIVE_READY=" + ((System.nanoTime() - start) / 1_000_000.0));
    System.out.flush();
    try (var input = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.UTF_8))) {
      String path;
      while ((path = input.readLine()) != null) {
        start = System.nanoTime();
        boolean valid = validate(path, registry);
        System.out.println("PHIVE_SAMPLE=" + ((System.nanoTime() - start) / 1_000_000.0) + "|" + (valid ? "valid" : "invalid"));
        System.out.flush();
      }
    }
  }
}
