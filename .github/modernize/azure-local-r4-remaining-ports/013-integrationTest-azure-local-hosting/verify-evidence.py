"""Task013 offline evidence readback; never builds/deploys or changes resources."""

import hashlib
import json
import pathlib
import re
import xml.etree.ElementTree as ET
from collections import Counter

import jsonschema


ROOT = pathlib.Path(__file__).resolve().parents[4]
PLAN = ROOT / ".github/modernize/azure-local-r4-remaining-ports"
WORK = pathlib.Path(__file__).resolve().parent
CHECKS = 0


def check(condition, message):
    global CHECKS
    assert condition, message
    CHECKS += 1
    print(f"PASS {CHECKS:02d}: {message}")


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def digest(data):
    return hashlib.sha256(data).hexdigest().upper()


def objects_digest(objects):
    return digest(json.dumps(objects, sort_keys=True, separators=(",", ":"), ensure_ascii=True).encode())


def tree_digest(directory):
    files = sorted(p for p in (ROOT / directory).rglob("*") if p.is_file())
    rows = [(p.relative_to(ROOT).as_posix(), digest(p.read_bytes())) for p in files]
    return len(rows), digest(json.dumps(rows, separators=(",", ":")).encode())


def main():
    for path, expected in {
        "samples/azure-local/aks": (1, "9607EBE415752888476434EED540276DA474D97069EBB1DA97736041646454D9"),
        "samples/azure-local/k3d": (4, "5915E6185731BBF139149EA285C5A696403DDB965B653D50616B0746122A2864"),
        "samples/templates": (9, "5D4B4347EA5155FCD160304D94F66A150CC5C5AF7CD168F90D1C62C4B16DE644"),
        ".github/modernize/azure-local-r4-remaining-ports/test-cases": (35, "85B8CEDF79BE206AD231B9DE9CD5E27F1693CD5107667F86814ED49B4E475E21"),
    }.items():
        check(tree_digest(path) == expected, f"protected bytes/listing: {path}")
    for path, expected in {
        "global.json": "B60392E97318D5F619B2A61DC36CCDE229AAE0D73E2C6BD445EF7E3321B67BA2",
        "Directory.Packages.props": "E6C1913B07404494FB5BAA7A2DA0452F83897EC257A039F20D2CEFBB965E2E90",
        "deploy/azure-local/r4/app.bicep": "6FF3B08BBFC6B5C401429FC1041418C9E6FFB71CCE17E801C49C8F154502F2D2",
        "deploy/azure-local/r4/bicepconfig.json": "B3D64B6C1125A4BF48144192BF055035EFB2C5ED69956215B0CD54279F925A8A",
        "deploy/azure-local/r4/README.md": "4A05BDAFF9B9AB8120B735133D5994C13984AFEE9DCC282E2B9FBEFB38C00DA1",
    }.items():
        check(digest((ROOT / path).read_bytes()) == expected, f"preserved SDK/packages/012 artifact: {path}")
    tasks = load(PLAN / ".metadata/tasks.json")["tasks"]
    previous = load(WORK / "summary-before013.json")["taskSummaries"]
    check(objects_digest([v for v in tasks if not v["id"].startswith("013-")]) ==
          "EC1CE722F287D1EB4D4A91729A42D81EF7AA31D347B8B6BE9F79D7FFB69681CB", "all001-012 task objects byte-semantic unchanged")
    check(objects_digest([v for v in previous if not v["id"].startswith("013-")]) ==
          "427E0F975AB62EE6A6EC0E9104DB1ADB0C026212E48C59401B4CE5E3CF0B0AE9", "complete pre013 historical summary retained")
    check(all("goalStatus" not in t for t in tasks), "goalStatus never placed in tasks.json")
    summary = load(PLAN / ".metadata/summary.json")
    schema = load(pathlib.Path.home() / ".copilot/installed-plugins/github-copilot-modernization/github-copilot-modernization/skills/create-modernization-plan/summary-schema.json")
    check(not list(jsonschema.Draft7Validator(schema).iter_errors(summary)), "WHOLE consolidated summary schema valid (unmodified schema)")
    check({t["id"] for t in tasks} == {t["id"] for t in summary["taskSummaries"]} and len(summary["taskSummaries"]) == 13,
          "exactly one consolidated entry for each of13tasks")
    for old in previous:
        if old["id"].startswith("013-"):
            continue
        current = next(t for t in summary["taskSummaries"] if t["id"] == old["id"])
        if old["type"] in ("integrationTest", "setupBaseline"):
            check(current["goalStatus"] == old["goalStatus"], f"historical goal/counts unchanged: {old['id']}")
    expected_counts = {
        "TelemetryOtlp": (11, 0), "KeycloakAuthentication": (14, 0),
        "ServiceCredentials": (11, 0), "S3ObjectStorage": (18, 0),
        "SqlServerContainer": (10, 0), "AzureLocalHosting": (9, 0),
        "SecretsConfiguration": (43, 0), "combined": (116, 0),
        "Web": (150, 0), "Api": (1922, 0), "Core": (1842, 0),
        "Azure": (239, 10), "SqlServer": (1685, 0), "R4Core": (2408, 1),
    }
    ns = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
    for suffix, (passed, skipped) in expected_counts.items():
        path = ROOT / f"TestResults/013-attempt1-{suffix}.trx"
        tree = ET.parse(path)
        results = tree.findall(".//t:UnitTestResult", ns)
        counts = Counter(t.attrib["outcome"] for t in results)
        check(len(results) == passed + skipped and counts["Passed"] == passed and counts["NotExecuted"] == skipped,
              f"TRX {suffix}: {len(results)}selected/{passed}passed/0failed/{skipped}existing skips")
        if suffix == "AzureLocalHosting":
            check(all(any(f"TcHost{i:03d}_" in r.attrib["testName"] for r in results) for i in range(1, 10)),
                  "all9frozen TC-HOST method identities actually executed")
    source = (ROOT / "test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/AzureLocalHostingPostMigrationIT.cs").read_text()
    check(len(re.findall(r"\[Fact\]", source)) == 9, "exact1:1nine Facts, no extra hosting methods")
    check(not re.search(r"\bSkip\s*=|DangerousAcceptAnyServerCertificateValidator|ServerCertificateCustomValidationCallback", source),
          "no skips or TLS validation bypass in new tests")
    print(f"Task013 evidence readback: {CHECKS}/{CHECKS} PASS. Real services/cluster remain UNVERIFIED.")


if __name__ == "__main__":
    main()
