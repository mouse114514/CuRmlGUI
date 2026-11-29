// lint_cmds.js -- static lint for the .cmd drivers in this folder.
//
// Two of these scripts broke twice in the same session, in ways that are
// invisible in the editor but fatal in cmd.exe. Lint them instead of
// finding out on the user's machine:
//
//   1. non-ASCII bytes: cmd.exe decodes batch files with the console code
//      page (GBK on zh-CN), and a multi-byte sequence can swallow or split
//      a line ("run_mem_check.cmd" became "_check.cmd").
//   2. a backslash right before a closing quote ("%VAR%\"": inside a
//      parenthesized block the backslash escapes the quote, so an expanded
//      "C:\Program Files (x86)\..." path splits at the first space.
//   3. parentheses inside echo text living in a block close the block early.
//
// Usage:  node lint_cmds.js [--fix-crlf]
// Exit:   0 clean, 1 violations found.

'use strict';
const fs = require('fs');
const path = require('path');

const DIR = __dirname;
const FILES = ['run_mem_check.cmd', 'selftest.cmd', 'arm.cmd', 'stop.cmd'];
const FIX = process.argv.includes('--fix-crlf');

let failures = 0;

for (const name of FILES) {
  const p = path.join(DIR, name);
  if (!fs.existsSync(p)) { console.log('  [SKIP] ' + name + ' (missing)'); continue; }

  const raw = fs.readFileSync(p);
  const nonAscii = [...raw].filter(b => b > 127).length;
  let s = raw.toString('latin1');
  s = s.replace(/\r\n/g, '\n').replace(/\n/g, '\r\n');
  if (FIX) fs.writeFileSync(p, s, 'utf8');

  const lines = s.split('\r\n');
  console.log('  ' + name.padEnd(22) + ' lines=' + lines.length
    + '  CRLF=' + (s.match(/\r\n/g) || []).length + '  nonASCII=' + nonAscii);

  if (nonAscii) {
    failures++;
    console.log('      !! non-ASCII bytes present: cmd.exe would decode them as GBK');
  }

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    const n = i + 1;
    const isRem = /^\s*rem\b/i.test(line);
    if (!isRem && /\\"/.test(line)) {
      failures++;
      console.log('      !! line ' + n + ' backslash before a closing quote (outside a comment)');
    }
    if (isRem) continue;
    if (/^\s*echo\b/i.test(line) && /[()]/.test(line)) {
      failures++;
      console.log('      !! line ' + n + ' echo text contains parentheses');
    }
  }
}

if (failures) {
  console.log('LINT FAILED: ' + failures + ' violation(s)');
  process.exit(1);
}
console.log('all batch files clean');