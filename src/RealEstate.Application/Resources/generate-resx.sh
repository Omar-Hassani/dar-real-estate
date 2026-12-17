#!/usr/bin/env bash
# Regenerates SharedResource.resx (English) and SharedResource.ar.resx (Arabic) from messages.tsv.
# Format of messages.tsv: key<TAB>english<TAB>arabic   (no & < > characters in texts)
set -euo pipefail
cd "$(dirname "$0")"

header='<?xml version="1.0" encoding="utf-8"?>
<!-- GENERATED from messages.tsv by generate-resx.sh. Edit messages.tsv, not this file. -->
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>'

for spec in "2:SharedResource.resx" "3:SharedResource.ar.resx"; do
  col="${spec%%:*}"; file="${spec#*:}"
  {
    echo "$header"
    awk -F'\t' -v c="$col" 'NF>=3 && $1 !~ /^#/ { printf "  <data name=\"%s\" xml:space=\"preserve\"><value>%s</value></data>\n", $1, $c }' messages.tsv
    echo "</root>"
  } > "$file"
done
echo "Generated $(grep -c . messages.tsv) entries."
