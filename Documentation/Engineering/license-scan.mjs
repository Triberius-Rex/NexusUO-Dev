#!/usr/bin/env bun
//
// Counts source-file license notices in the tracked trees and lists the
// tracked binaries. Read-only: it opens no shard files and writes nothing.
// Run from the repository root:
//
//   bun Documentation/Engineering/license-scan.mjs
//
// The categories match Documentation/Engineering/licensing.md. A file with
// no matching notice is counted as "no header" and is covered by the
// provenance record in that document, not by a guessed header.
//
import { readdirSync, readFileSync, statSync } from "node:fs";
import { execFileSync } from "node:child_process";
import { join } from "node:path";

const roots = ["Server", "Scripts", "Headless", "Server.Tests", "Application"];

const categories = [
  ["NexusUO GPL-3.0-or-later (SPDX)", (t) => t.includes("SPDX-License-Identifier: GPL-3.0-or-later")],
  ["ModernUO GPL-3.0-or-later", (t) => /either version 3 of the License, or/.test(t)],
  ["RunUO GPL-2.0-or-later", (t) => /either version 2 of the License, or/.test(t)],
  ["X-RunUO LGPL-3.0-or-later", (t) => t.includes("GNU Lesser General Public")],
  ["Vita-Nex MIT", (t) => t.includes("The MIT License")]
];

const counts = new Map(categories.map(([name]) => [name, 0]));
counts.set("no header", 0);
const unknown = [];

function walk(dir, out) {
  let entries;
  try {
    entries = readdirSync(dir);
  } catch {
    return;
  }

  for (const entry of entries) {
    if (entry === "bin" || entry === "obj") continue;
    const path = join(dir, entry);
    const info = statSync(path);
    if (info.isDirectory()) walk(path, out);
    else if (entry.endsWith(".cs")) out.push(path);
  }
}

const files = [];
for (const root of roots) walk(root, files);

for (const file of files) {
  const text = readFileSync(file, "utf8").replace(/^\uFEFF/, "");
  const head = text.split(/\r?\n/).slice(0, 40).join("\n");
  const match = categories.find(([, test]) => test(head));
  if (match) {
    counts.set(match[0], counts.get(match[0]) + 1);
  } else {
    counts.set("no header", counts.get("no header") + 1);
    if (/licen[cs]e|copyright/i.test(head)) unknown.push(file);
  }
}

console.log(`Source files scanned: ${files.length} (${roots.join(", ")}, excluding bin/obj)`);
for (const [name] of categories) console.log(`  ${name}: ${counts.get(name)}`);
console.log(`  no header: ${counts.get("no header")}`);
if (unknown.length > 0) {
  console.log("Files with license-like words but no known header:");
  for (const file of unknown) console.log(`  ${file}`);
}

let tracked = [];
try {
  tracked = execFileSync("git", ["ls-files"], { encoding: "utf8" }).split(/\r?\n/);
} catch {
  // Not a git checkout: the source counts above still stand.
}
const binaries = tracked.filter((file) => /\.(dll|exe|so|dylib|zip|rar|7z|nupkg)$/i.test(file));
console.log(`Tracked binaries: ${binaries.length}`);
for (const file of binaries) console.log(`  ${file}`);
