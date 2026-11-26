// Adds or updates UI strings in both resource files at once, so Arabic and English stay in sync (D21).
// Usage:  node scripts/resx-upsert.mjs < strings.json
//   strings.json: { "Key": ["Arabic text", "English text"], "Old_Key": null }   (null removes a key)
// Rewrites src/CarRental.Web/Resources/SharedResource.{ar,en}.resx with one entry per key, sorted.
import { readFileSync, writeFileSync } from 'node:fs';

const input = JSON.parse(readFileSync(0, 'utf8'));
const escape = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const unescape = s => s.replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&amp;/g, '&');
const entryPattern = /<data name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>\s*<\/data>/g;

for (const [lang, index] of [['ar', 0], ['en', 1]]) {
  const file = `src/CarRental.Web/Resources/SharedResource.${lang}.resx`;
  const xml = readFileSync(file, 'utf8');
  const header = xml.slice(0, xml.search(/\s*<data name=/));

  const entries = new Map();
  for (const [, key, value] of xml.matchAll(entryPattern)) {
    entries.set(key, unescape(value)); // a duplicate key keeps its last value
  }

  for (const [key, values] of Object.entries(input)) {
    if (values === null) {
      entries.delete(key);
    } else {
      entries.set(key, values[index]);
    }
  }

  const keys = [...entries.keys()].sort((a, b) => a.localeCompare(b, 'en', { sensitivity: 'base' }) || (a < b ? -1 : 1));
  let out = header.trimEnd() + '\n';
  for (const key of keys) {
    out += `  <data name="${key}" xml:space="preserve">\n    <value>${escape(entries.get(key))}</value>\n  </data>\n`;
  }

  writeFileSync(file, out + '</root>\n', 'utf8');
  console.log(`${file}: ${keys.length} keys`);
}
