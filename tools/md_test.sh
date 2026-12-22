#!/usr/bin/env bash
# Markdown çevirici birim testi (md.js): biçimler, bağlantılar, HTML kaçışı. Tarayıcı ve panel açmaz. Kullanım: tools/md_test.sh
set -u
cd "$(dirname "$0")/.."
node tools/md_test.mjs
