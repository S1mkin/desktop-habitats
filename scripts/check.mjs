import { readdir } from "node:fs/promises";
import { spawnSync } from "node:child_process";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("..", import.meta.url));
const files = [path.join(root, "serve.mjs")];

async function collect(directory) {
  let entries;
  try {
    entries = await readdir(directory, { withFileTypes: true });
  } catch {
    return;
  }
  for (const entry of entries) {
    if (entry.isFile() && entry.name.endsWith(".js")) {
      files.push(path.join(directory, entry.name));
    } else if (entry.isDirectory()) {
      await collect(path.join(directory, entry.name));
    }
  }
}

const scenes = path.join(root, "scenes");
for (const scene of await readdir(scenes, { withFileTypes: true })) {
  if (!scene.isDirectory()) continue;
  await collect(path.join(scenes, scene.name, "src"));
}
await collect(path.join(root, "scenes", "shared"));
await collect(path.join(root, "ui"));

let failed = 0;
for (const file of files) {
  const result = spawnSync(process.execPath, ["--check", file], { stdio: "inherit" });
  if (result.status !== 0) failed++;
}
if (failed) {
  console.error(`Syntax check failed for ${failed} file(s).`);
  process.exit(1);
}
console.log(`Checked ${files.length} JavaScript files.`);
