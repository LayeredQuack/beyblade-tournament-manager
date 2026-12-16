#!/usr/bin/env node
import { readFileSync, readdirSync, mkdirSync, writeFileSync } from 'fs';
import { fileURLToPath } from 'url';
import { dirname, join } from 'path';

const __filename = fileURLToPath(import.meta.url);
const __dirname = dirname(__filename);

const SOCKET_MESSAGE_DIR = join(__dirname, '../SocketMessage');
const OUTPUT_DIR = join(__dirname, '../../../client/src/generated/socket-message');
const OUTPUT_FILE = join(OUTPUT_DIR, 'index.ts');

function toCamelCase(name) {
  if (!name) return name;
  return name.charAt(0).toLowerCase() + name.slice(1);
}

function splitTopLevel(input, delimiter = ',') {
  const parts = [];
  let current = '';
  let angleDepth = 0;
  let parenDepth = 0;
  let bracketDepth = 0;
  let inQuotes = false;

  for (let i = 0; i < input.length; i++) {
    const ch = input[i];
    const prev = input[i - 1];

    if (ch === '"' && prev !== '\\') {
      inQuotes = !inQuotes;
      current += ch;
      continue;
    }

    if (!inQuotes) {
      if (ch === '<') angleDepth++;
      else if (ch === '>') angleDepth = Math.max(0, angleDepth - 1);
      else if (ch === '(') parenDepth++;
      else if (ch === ')') parenDepth = Math.max(0, parenDepth - 1);
      else if (ch === '[') bracketDepth++;
      else if (ch === ']') bracketDepth = Math.max(0, bracketDepth - 1);

      if (
        ch === delimiter &&
        angleDepth === 0 &&
        parenDepth === 0 &&
        bracketDepth === 0
      ) {
        parts.push(current.trim());
        current = '';
        continue;
      }
    }

    current += ch;
  }

  if (current.trim()) {
    parts.push(current.trim());
  }

  return parts;
}

function splitTopLevelPair(inner) {
  let depth = 0;
  let inQuotes = false;

  for (let i = 0; i < inner.length; i++) {
    const ch = inner[i];
    const prev = inner[i - 1];

    if (ch === '"' && prev !== '\\') {
      inQuotes = !inQuotes;
      continue;
    }

    if (!inQuotes) {
      if (ch === '<') depth++;
      else if (ch === '>') depth = Math.max(0, depth - 1);
      else if (ch === ',' && depth === 0) {
        return [inner.slice(0, i).trim(), inner.slice(i + 1).trim()];
      }
    }
  }

  return [inner.trim(), 'unknown'];
}

function mapCSharpType(rawType, genericParams = new Set()) {
  let t = rawType.trim().replace(/\s+/g, ' ');
  if (t.startsWith('global::')) {
    t = t.slice('global::'.length);
  }

  let nullable = false;
  if (t.endsWith('?')) {
    nullable = true;
    t = t.slice(0, -1).trim();
  }

  const wrapNull = (ts) => (nullable ? `${ts} | null` : ts);

  if (genericParams.has(t)) {
    return wrapNull(t);
  }

  if (t.endsWith('[]')) {
    const inner = t.slice(0, -2).trim();
    return wrapNull(`${mapCSharpType(inner, genericParams)}[]`);
  }

  const dictMatch = t.match(
    /^(?:IReadOnlyDictionary|IDictionary|Dictionary)<(.+)>$/
  );
  if (dictMatch) {
    const [rawKey, rawVal] = splitTopLevelPair(dictMatch[1]);
    const tsKey = mapCSharpType(rawKey, genericParams);
    const keyType = tsKey === 'string' || tsKey === 'number' ? tsKey : 'string';
    const tsVal = mapCSharpType(rawVal, genericParams);
    return wrapNull(`Record<${keyType}, ${tsVal}>`);
  }

  const listMatch = t.match(
    /^(?:IReadOnlyList|IList|List|IEnumerable|ICollection)<(.+)>$/
  );
  if (listMatch) {
    return wrapNull(`${mapCSharpType(listMatch[1], genericParams)}[]`);
  }

  switch (t) {
    case 'string':
    case 'Guid':
    case 'DateTime':
    case 'DateTimeOffset':
    case 'DateOnly':
    case 'TimeOnly':
      return wrapNull('string');
    case 'int':
    case 'long':
    case 'short':
    case 'byte':
    case 'sbyte':
    case 'uint':
    case 'ulong':
    case 'ushort':
    case 'float':
    case 'double':
    case 'decimal':
      return wrapNull('number');
    case 'bool':
      return wrapNull('boolean');
    case 'object':
      return wrapNull('Record<string, unknown>');
    default:
      return wrapNull(t);
  }
}

function parseParamList(paramsRaw, genericParams) {
  const fields = [];
  for (const rawParam of splitTopLevel(paramsRaw)) {
    const noDefault = rawParam.split('=')[0].trim();
    if (!noDefault) continue;

    const paramParts = noDefault.match(/^(.+?)\s+([A-Za-z_]\w*)$/);
    if (!paramParts) continue;

    const csType = paramParts[1].trim();
    const propName = toCamelCase(paramParts[2].trim());
    fields.push({
      name: propName,
      type: mapCSharpType(csType, genericParams),
    });
  }
  return fields;
}

function parseInitProperties(bodyRaw, genericParams) {
  const fields = [];
  const propRegex =
    /public\s+([^\r\n;{]+?)\s+([A-Za-z_]\w*)\s*\{\s*(?:get\s*;\s*(?:init|set)\s*;|(?:init|set)\s*;\s*get\s*;)\s*\}/g;
  let match;
  while ((match = propRegex.exec(bodyRaw)) !== null) {
    const csType = match[1].trim();
    const propName = toCamelCase(match[2].trim());
    fields.push({
      name: propName,
      type: mapCSharpType(csType, genericParams),
    });
  }
  return fields;
}

function parseCSharpFile(content) {
  const withoutComments = content
    .replace(/\/\*[\s\S]*?\*\//g, '')
    .replace(/\/\/[^\r\n]*/g, '');

  const constantMaps = new Map();
  const records = [];

  // Parse public static class constant blocks
  const staticClassRegex = /public\s+static\s+class\s+(\w+)\s*\{([\s\S]*?)\n\}/g;
  let classMatch;
  while ((classMatch = staticClassRegex.exec(withoutComments)) !== null) {
    const className = classMatch[1];
    const body = classMatch[2];
    const constRegex = /public\s+const\s+string\s+(\w+)\s*=\s*"([^"]*)"\s*;/g;
    const entries = [];
    let constMatch;
    while ((constMatch = constRegex.exec(body)) !== null) {
      entries.push({ key: constMatch[1], value: constMatch[2] });
    }
    if (entries.length > 0) {
      constantMaps.set(className, entries);
    }
  }

  // Parse public [sealed] record Name<T>(...) optionally followed by { init properties }
  const recordRegex =
    /public\s+(?:sealed\s+)?record\s+(\w+)(?:<([^>]+)>)?\s*\(([\s\S]*?)\)(?:\s*\{([\s\S]*?)\n\})?/g;
  let recMatch;
  while ((recMatch = recordRegex.exec(withoutComments)) !== null) {
    const recordName = recMatch[1];
    const genericsRaw = recMatch[2] ?? '';
    const paramsRaw = recMatch[3] ?? '';
    const bodyRaw = recMatch[4] ?? '';

    const genericParams = new Set(
      splitTopLevel(genericsRaw)
        .map((g) => g.trim().split(/\s+/)[0])
        .filter(Boolean)
    );

    const positionalFields = parseParamList(paramsRaw, genericParams);
    const bodyFields = parseInitProperties(bodyRaw, genericParams);
    const fields = [...positionalFields, ...bodyFields];

    if (fields.length === 0) continue;

    records.push({
      name: recordName,
      generics: Array.from(genericParams),
      fields,
    });
  }

  return { constantMaps, records };
}

function generateTypeScript({ constantMaps, records }) {
  const lines = [
    '// AUTO-GENERATED from server/BeybladeTournamentServer/SocketMessage - DO NOT EDIT',
    '',
  ];

  for (const [className, entries] of constantMaps.entries()) {
    lines.push(`export const ${className} = {`);
    for (const { key, value } of entries) {
      lines.push(`  ${toCamelCase(key)}: '${value.replace(/'/g, "\\'")}',`);
    }
    lines.push('} as const;');
    lines.push('');
    lines.push(
      `export type ${className}Value = (typeof ${className})[keyof typeof ${className}];`
    );
    lines.push('');
  }

  const seenInterfaces = new Set();
  for (const rec of records) {
    const key = `${rec.name}<${rec.generics.length}>`;
    if (seenInterfaces.has(key)) continue;
    seenInterfaces.add(key);

    const typeParams =
      rec.generics.length > 0 ? `<${rec.generics.join(', ')}>` : '';
    lines.push(`export interface ${rec.name}${typeParams} {`);
    for (const field of rec.fields) {
      lines.push(`  ${field.name}: ${field.type};`);
    }
    lines.push('}');
    lines.push('');
  }

  return lines.join('\n');
}

function main() {
  const files = readdirSync(SOCKET_MESSAGE_DIR)
    .filter((f) => f.endsWith('.cs') && f !== 'SocketGenerationSpec.cs')
    .sort();

  const mergedConstants = new Map();
  const allRecords = [];

  for (const file of files) {
    const content = readFileSync(join(SOCKET_MESSAGE_DIR, file), 'utf-8');
    const parsed = parseCSharpFile(content);

    for (const [cls, entries] of parsed.constantMaps.entries()) {
      const existing = mergedConstants.get(cls) ?? [];
      mergedConstants.set(cls, existing.concat(entries));
    }

    allRecords.push(...parsed.records);
  }

  mkdirSync(OUTPUT_DIR, { recursive: true });
  const tsOutput = generateTypeScript({
    constantMaps: mergedConstants,
    records: allRecords,
  });
  writeFileSync(OUTPUT_FILE, tsOutput, 'utf-8');

  console.log(
    `Generated ${mergedConstants.size} constant groups and ${allRecords.length} interfaces -> ${OUTPUT_FILE}`
  );
}

main();