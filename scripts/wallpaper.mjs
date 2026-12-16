import { spawnSync } from "node:child_process";
import path from "node:path";
import { fileURLToPath } from "node:url";

const action = process.argv[2] === "uninstall" ? "uninstall" : "install";
const root = path.resolve(fileURLToPath(new URL("..", import.meta.url)));
const args = process.argv.slice(3);
let result;

if (process.platform === "win32") {
  const script = path.join(root, "wallpaper", action + ".ps1");
  result = spawnSync(
    "powershell",
    ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, ...args],
    { stdio: "inherit" },
  );
} else if (process.platform === "darwin") {
  const script = path.join(root, "wallpaper", action + ".sh");
  result = spawnSync("sh", [script], { stdio: "inherit" });
} else {
  console.error("Desktop wallpaper installation is supported on macOS and Windows.");
  process.exit(1);
}

process.exit(result.status ?? 1);
