#!/usr/bin/env bash
# Aynı iş alanı kuralı (arayüz tarafı): tools/ayni_is_test.mjs. Tarayıcı ve panel açmaz.
set -u
cd "$(dirname "$0")/.."
node tools/ayni_is_test.mjs
