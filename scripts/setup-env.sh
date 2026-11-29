#!/usr/bin/env bash
# Creates .env from .env.example and fills placeholders with generated values.
# Existing values are never overwritten: missing keys are appended, existing
# keys are left untouched.
set -euo pipefail
cd "$(dirname "$0")/.."

python3 - <<'PY'
import secrets
import string
import pathlib

example = pathlib.Path(".env.example")
target = pathlib.Path(".env")
values = {}
if target.exists():
    for line in target.read_text().splitlines():
        if line and not line.startswith("#") and "=" in line:
            key, value = line.split("=", 1)
            values[key.strip()] = value

def password(length=24):
    alphabet = string.ascii_letters + string.digits
    return "".join(secrets.choice(alphabet) for _ in range(length))

generated = {
    "MSSQL_SA_PASSWORD": "Local_" + password() + "_1",
    "APP_DB_PASSWORD": "Local_" + password() + "_2",
    "MIGRATOR_DB_PASSWORD": "Local_" + password() + "_3",
    "JWT_SIGNING_KEY": secrets.token_urlsafe(48),
    "INTERNAL_SERVICE_TOKEN": secrets.token_urlsafe(32),
    "RABBITMQ_PASSWORD": "Local_" + password() + "_4",
}

content = example.read_text().splitlines()
output = []
for line in content:
    if line and not line.startswith("#") and "=" in line:
        key, value = line.split("=", 1)
        key = key.strip()
        if key in values and values[key] != "":
            output.append(f"{key}={values[key]}")
            continue
        if key in generated:
            output.append(f"{key}={generated[key]}")
            continue
        output.append(line)
    else:
        output.append(line)

target.write_text("\n".join(output) + "\n")
print(f"Wrote {target} (values from an existing .env were preserved).")
PY

chmod 600 .env 2>/dev/null || true
echo "Next: docker compose up --build"
