import assert from "node:assert/strict";
import { execFileSync, spawn } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { chromium } from "playwright-core";

const program = resolve(import.meta.dirname, "../../publish/shardwell.exe");
const screenshots = resolve(import.meta.dirname, "../../artifacts");
const work = mkdtempSync(join(tmpdir(), "shardwell-e2e-"));
const env = { ...process.env, SHARDWELL_PASSWORD: "browser test passphrase", SHARDWELL_REPO: join(work, "vault") };
const run = (...args) => execFileSync(program, args, { env, encoding: "utf8" });
const source = join(work, "projects");
let server;
let browser;

async function openServer() {
  server = spawn(program, ["ui", "--port", "41820"], { env });
  return new Promise((done, fail) => {
    server.stdout.on("data", (text) => {
      const address = /http:\S+/.exec(text)?.[0];
      if (address) done(address);
    });
    server.on("exit", () => fail(new Error("the server stopped")));
  });
}

try {
  mkdirSync(screenshots, { recursive: true });
  mkdirSync(join(source, "notes"), { recursive: true });
  run("init", "--iterations", "210000");
  const address = await openServer();
  browser = await chromium.launch({ channel: "msedge", headless: true });
  const page = await browser.newPage({ viewport: { width: 1280, height: 860 } });
  const problems = [];
  page.on("pageerror", (error) => problems.push(error.message));
  page.on("console", (message) => message.type() === "error" && problems.push(message.text()));

  await page.goto(address.split("#")[0]);
  await page.getByText("This page needs its key").waitFor();
  await page.goto(address);
  await page.reload();
  await page.getByText("No snapshots yet").waitFor();
  assert.ok(!page.url().includes("token"));

  for (let version = 0; version < 5; version++) {
    writeFileSync(join(source, "notes", "plan.txt"), `plan ${version}\n`.repeat(5000));
    writeFileSync(join(source, `sketch-${version}.bin`), Buffer.alloc(90000, version));
    run("backup", source, "--tag", version % 2 ? "daily" : "weekly");
  }
  await page.getByRole("button", { name: "Look again" }).click();
  await page.getByRole("heading", { name: "6 files" }).waitFor();
  await page.getByRole("button", { name: "projects", exact: true }).click();
  await page.getByRole("button", { name: "notes", exact: true }).waitFor();
  await page.screenshot({ path: join(screenshots, "desktop.png") });

  await page.getByRole("checkbox", { name: "Select notes" }).check();
  await page.getByRole("button", { name: "Restore 1 item" }).click();
  const target = join(work, "restored");
  await page.getByLabel("Folder to restore into").fill("relative");
  await page.getByRole("dialog").getByRole("button", { name: "Restore 1 item" }).click();
  await page.getByRole("alert").waitFor();
  assert.equal(problems.splice(0).filter((text) => !text.includes("400")).length, 0);
  await page.getByLabel("Folder to restore into").fill(target);
  await page.keyboard.press("Enter");
  await page.getByText("Restored 1 file").waitFor();
  assert.deepEqual(readFileSync(join(target, "projects", "notes", "plan.txt")), readFileSync(join(source, "notes", "plan.txt")));
  await page.keyboard.press("Escape");

  await page.getByRole("button", { name: "Check repository" }).click();
  await page.getByRole("button", { name: "Read all data" }).click();
  await page.getByText("No damage found").waitFor();
  await page.getByRole("button", { name: "Close" }).click();

  await page.setViewportSize({ width: 390, height: 844 });
  await page.locator("ol button").nth(2).click();
  await page.getByRole("heading", { name: "4 files" }).waitFor();
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  await page.screenshot({ path: join(screenshots, "mobile.png"), fullPage: true });
  await page.getByRole("button", { name: "Restore everything" }).click();
  await page.screenshot({ path: join(screenshots, "dialog.png") });
  await page.keyboard.press("Escape");
  assert.deepEqual(problems, []);

  server.kill();
  await page.getByRole("button", { name: "projects", exact: true }).click();
  await page.getByText("Shardwell is not answering").waitFor();
  process.stdout.write("Browser checks passed\n");
} finally {
  await browser?.close();
  server?.kill();
  rmSync(work, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
}
