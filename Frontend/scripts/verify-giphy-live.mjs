import fs from "node:fs";
import assert from "node:assert/strict";
import { createGiphyClient } from "../src/utils/giphy.mjs";

// Read the local key without placing it in command arguments, logs or reports.
const line = fs.readFileSync(new URL("../../.env", import.meta.url), "utf8")
  .split(/\r?\n/).find((line) => /^\s*GIPHY_API_KEY\s*=/.test(line));
const raw = line?.slice(line.indexOf("=") + 1).trim() || "";
const apiKey = /^["']/.test(raw) ? raw.slice(1, -1) : raw.replace(/\s+#.*$/, "").trim();
assert.ok(apiKey, "GIPHY key is empty");
const statuses = [];
const origin = "http://localhost:8080";
const client = createGiphyClient(apiKey, { request: async (url, options) => {
  const response = await fetch(url, { ...options, headers: { Origin: origin } });
  statuses.push({ status: response.status, cors: response.headers.get("access-control-allow-origin") });
  return response;
} });

try {
  const trending = await client.trending(0);
  const search = await client.search("happy", 0);
  assert.ok(trending.gifs.length > 0, "No trending results");
  assert.ok(search.gifs.length > 0, "No search results");
  assert.ok(statuses.every(({ cors }) => cors === "*" || cors === origin), "Provider CORS does not allow this app");
  const media = await fetch(search.gifs[0].previewUrl, {
    headers: { Range: "bytes=0-1023" }, signal: AbortSignal.timeout(15000),
  });
  const mediaType = media.headers.get("content-type");
  assert.ok(media.ok, "GIF preview could not be fetched");
  assert.ok(mediaType?.startsWith("image/"), "GIF preview is not an image");
  await media.body?.cancel();
  console.log(JSON.stringify({
    trendingResults: trending.gifs.length, searchResults: search.gifs.length, apiResponses: statuses,
    previewStatus: media.status, previewType: mediaType, paginationAvailable: search.nextOffset !== null,
  }));
} catch (error) {
  console.error(JSON.stringify({ verified: false, error: error.message, networkCode: error.cause?.code, apiResponses: statuses }));
  process.exitCode = 1;
}
