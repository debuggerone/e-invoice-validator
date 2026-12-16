"""Classify disagreements with a named reference at the first differing validation stage."""


def classify(row, external):
    if row.get("error"):
        return ["execution-error"]
    if row.get("match"):
        return []
    kinds = []
    details = row.get("details", {})
    if details.get("scenarioMatch") is False:
        kinds.append("scenario-disagreement")
    if details.get("stageMatch") is False:
        kinds.append("rule-stage-disagreement")
    if details.get("locationDifferences"):
        kinds.append("location-disagreement")
    reference_valid = row.get(external + "Valid")
    if row.get("nativeValid") is True and reference_valid is False:
        kinds.append("native-accepts-reference-rejects")
    elif row.get("nativeValid") is False and reference_valid is True:
        kinds.append("native-rejects-reference-accepts")
    for stage in ("Xml", "Schema"):
        key = stage + "Valid"
        reference = row.get(external + key)
        if reference is not None and row.get("native" + key) != reference:
            kinds.append(stage.lower() + "-stage-disagreement")
    if row.get("missing"):
        kinds.append("missing-rule-or-severity")
    if row.get("extra"):
        kinds.append("extra-rule-or-severity")
    if row.get("nativeComplete") is False and row.get("nativeSchemaValid") is True:
        kinds.append("incomplete-native-evaluation")
    return kinds or ["non-comparable-diagnostics"]
