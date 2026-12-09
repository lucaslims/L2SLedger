#!/bin/sh
# Generates /app/dist/env-config.js at runtime
# with WHITELISTED VITE_* environment variables from the container.
# Uses explicit whitelist for security (prevents accidental exposure).
#
# Security: Only variables in ALLOWED_VARS are exported to window.__ENV__.
# Any other variable in the container environment (including DB_PASSWORD) is not written.

set -e

ENV_FILE="/tmp/env-config.js"
TMP_FILE="$(mktemp)"

json_escape() {
  # JSON.stringify escapes quotes, backslashes and control characters, including values on
  # a single line (the previous sed pipeline did not). Node is kept in the runtime image
  # because only npm is removed there.
  node -e 'process.stdout.write(JSON.stringify(process.argv[1]).slice(1, -1))' -- "$1"
}

# Explicit whitelist of allowed variables
ALLOWED_VARS="
  VITE_API_BASE_URL
  VITE_FIREBASE_API_KEY
  VITE_FIREBASE_AUTH_DOMAIN
  VITE_FIREBASE_PROJECT_ID
  VITE_FIREBASE_STORAGE_BUCKET
  VITE_FIREBASE_MESSAGING_SENDER_ID
  VITE_FIREBASE_APP_ID
  VITE_EMAIL_VERIFICATION_RESEND_COOLDOWN
"

# Build the JS file
printf 'window.__ENV__ = {\n' > "$TMP_FILE"

COUNT=0
for VAR in $ALLOWED_VARS; do
  # Read only the explicitly allowed variable without eval expansion
  VALUE=$(printenv "$VAR" 2>/dev/null || true)
  
  # Only export if the variable is set and non-empty
  if [ -n "$VALUE" ]; then
    # Serialize as JSON-safe strings to avoid breaking env-config.js
    ESCAPED_VALUE=$(json_escape "$VALUE")
    printf '  "%s": "%s",\n' "$VAR" "$ESCAPED_VALUE" >> "$TMP_FILE"
    COUNT=$((COUNT + 1))
  fi
done

printf '};\n' >> "$TMP_FILE"

# Atomically replace the target file
mv "$TMP_FILE" "$ENV_FILE"

echo "[env.sh] env-config.js generated with ${COUNT} whitelisted variable(s)"
echo "[env.sh] Security: non-whitelisted vars excluded"

# Execute the CMD (serve)
exec "$@"
