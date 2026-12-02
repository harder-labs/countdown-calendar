"""Exercise installer prompts and Azure calls without credentials, network, or billable resources."""
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
FAKE_KEY = "re_test_not_a_real_key"
DIGEST = "sha256:" + "a" * 64

class InstallerTest(unittest.TestCase):
    def run_installer(self, consent="y", public=True, fail_deploy=False, full_quota=False, reuse=False, fail_validation=False):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)
            log = path / "calls.jsonl"
            fake_az = path / "az"
            fake_az.write_text('''#!/usr/bin/env python3
import json, os, pathlib, sys
args = sys.argv[1:]
with open(os.environ['CALL_LOG'], 'a') as out:
    out.write(json.dumps(args) + '\\n')
command = args[:2]
if command == ['account', 'show']:
    print('fake-subscription' if 'id' in args else 'Fake subscription')
elif args[:3] == ['containerapp', 'env', 'list']:
    print('1' if os.environ['REUSE_ENV'] == '1' else '0')
elif args[:3] == ['containerapp', 'env', 'show']:
    print('East US' if 'location' in args else '/subscriptions/fake/resourceGroups/existing/providers/Microsoft.App/managedEnvironments/shared')
elif command == ['containerapp', 'list-usages']:
    print('1\\n1' if os.environ['FULL_QUOTA'] == '1' and 'eastus' in args else '0\\n1')
elif command == ['provider', 'show']:
    print('Registered')
elif command == ['group', 'exists']:
    print('false')
elif command == ['acr', 'build']:
    assert (pathlib.Path(args[args.index('-t') + 2]) / 'Dockerfile').is_file()
elif command == ['acr', 'repository']:
    print('sha256:' + 'a' * 64)
elif command == ['acr', 'show']:
    print('fake.azurecr.io')
elif args[:3] == ['deployment', 'group', 'validate']:
    if os.environ['FAIL_VALIDATION'] == '1':
        sys.exit(1)
elif args[:3] == ['deployment', 'group', 'create']:
    p = pathlib.Path(args[args.index('--parameters') + 1][1:])
    assert p.stat().st_mode & 0o777 == 0o600
    params = json.loads(p.read_text())['parameters']
    assert params['resendApiKey']['value'] == 're_test_not_a_real_key'
    assert params['adminEmail']['value'] == 'admin@example.test'
    assert params['image']['value'].endswith('sha256:' + 'a' * 64)
    if os.environ['REUSE_ENV'] == '1':
        assert params['existingEnvironmentResourceId']['value'].endswith('/shared')
        assert params['location']['value'] == 'eastus'
    if os.environ['FAIL_DEPLOY'] == '1':
        sys.exit(1)
elif args[:3] == ['deployment', 'group', 'show']:
    print('fake.azurecontainerapps.io')
''')
            # Use an absolute Python path to avoid recursing into our own mock.
            import sys
            fake_az.write_text(fake_az.read_text().replace("#!/usr/bin/env python3", "#!" + sys.executable))
            python = path / "python3"
            python.write_text(
                '#!/usr/bin/env bash\n'
                'if [[ $# == 1 && $1 == - ]]; then\n'
                '  cat >/dev/null\n'
                '  [[ "$PUBLIC_IMAGE" == 1 ]] && echo "ghcr.io/harder-labs/daydropcal@' + DIGEST + '"\n'
                '  exit 0\n'
                'fi\n'
                'exec "' + sys.executable + '" "$@"\n'
            )
            curl = path / "curl"
            curl.write_text("#!/bin/sh\nexit 0\n")
            for executable in [fake_az, python, curl]:
                executable.chmod(0o755)
            env = dict(os.environ, PATH=str(path) + os.pathsep + os.environ["PATH"],
                       CALL_LOG=str(log), PUBLIC_IMAGE=str(int(public)), FAIL_DEPLOY=str(int(fail_deploy)),
                       TMPDIR=str(path), FULL_QUOTA=str(int(full_quota)), REUSE_ENV=str(int(reuse)), FAIL_VALIDATION=str(int(fail_validation)))
            regions = "y\nexisting\nshared\n" if reuse else "\ncentralus\n" if full_quota else "\n"
            answers = f"\n{regions}2026\nadmin@example.test\ncalendar@example.test\n\n{consent}\n{FAKE_KEY}\n"
            result = subprocess.run(["bash", "scripts/setup-azure.sh"], cwd=ROOT, input=answers,
                                    text=True, env=env, capture_output=True, timeout=30)
            calls = [json.loads(line) for line in log.read_text().splitlines()]
            self.assertNotIn(FAKE_KEY, result.stdout + result.stderr + log.read_text())
            self.assertFalse(list(path.glob("tmp*/parameters.json")), "Secret file was not removed")
            return result, calls

    def test_cancel(self):
        result, calls = self.run_installer(consent="n")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("No resources created", result.stdout)
        self.assertTrue(all(a[0] == "account" or a[0] == "containerapp" for a in calls))

    def test_public_release(self):
        result, calls = self.run_installer()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("https://fake.azurecontainerapps.io/admin/login", result.stdout)
        self.assertFalse(any(a[0] == "acr" for a in calls))

    def test_azure_build(self):
        result, calls = self.run_installer(public=False)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("additional monthly", result.stdout)
        self.assertTrue(any(a[:2] == ["acr", "build"] for a in calls))

    def test_region_quota(self):
        result, calls = self.run_installer(full_quota=True)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("No free Container Apps environment quota in eastus", result.stdout)
        create = next(a for a in calls if a[:2] == ["group", "create"])
        self.assertIn("centralus", create)

    def test_reuse_existing_environment(self):
        result, calls = self.run_installer(reuse=True)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("existing apps and settings will not be changed", result.stdout)
        self.assertFalse(any(a[:2] == ["containerapp", "list-usages"] for a in calls))

    def test_validation_failure_before_build(self):
        result, calls = self.run_installer(public=False, fail_validation=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Azure cannot provision", result.stdout)
        self.assertFalse(any(a[0] == "acr" for a in calls))

    def test_failed_deploy(self):
        result, calls = self.run_installer(fail_deploy=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Resources may remain billable", result.stdout)
        self.assertFalse(any("delete" in a for a in calls))

if __name__ == "__main__":
    unittest.main()
