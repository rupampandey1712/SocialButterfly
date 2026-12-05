// Local stand-in for the documented NIM /v1/chat/completions contract.
// Model names select deterministic test scenarios; these are not real NIM models.
const http = require("node:http");
http.createServer(async (req, res) => {
  const send = (status, body) => {
    res.writeHead(status, { "Content-Type": "application/json" });
    res.end(JSON.stringify(body));
  };
  const body = req.body;
  if (req.method === "POST" && req.url === "/v1/embeddings") {
    if (req.headers.authorization !== "Bearer simulation-only" || !Array.isArray(body?.input) || !["query", "passage"].includes(body.input_type) || body.encoding_format !== "float") return send(422, { error: "Invalid embedding request contract" });
    if (body.input.some((text) => text.includes("SIMULATE_EMBED_429"))) return send(429, { error: "simulation provider error" });
    return send(200, { object: "list", model: body.model, data: body.input.map((text, index) => ({ object: "embedding", index, embedding: /garden/i.test(text) ? [1, 0, 0, 0] : [0, 1, 0, 0] })), usage: { prompt_tokens: 10, total_tokens: 10 } });
  }
  if (req.method !== "POST" || req.url !== "/v1/chat/completions") return send(501, { error: "Endpoint not modeled" });
  if (!body?.model || !Array.isArray(body.messages) || !body.messages.length ||
      body.messages.at(-1).role !== "user" || body.stream === true ||
      !(body.max_tokens > 0) || body.max_completion_tokens !== undefined ||
      req.headers.authorization !== "Bearer simulation-only") {
    return send(422, { error: "Invalid chat completion contract or simulation credentials" });
  }
  const model = body.model;
  const input = body.messages.at(-1).content;
  const text = typeof input === "string" ? input : input.map((part) => part.text || "").join("");
  let state;
  try { state = JSON.parse(text); } catch { /* Legacy free-text prompt. */ }
  const step = state?.Steps?.length;
  if (model.startsWith("error-")) return send(Number(model.slice(6)), { error: { message: "upstream-secret", type: "provider_error" } });
  if (model === "review-failure" && step === 2) return send(503, { error: { message: "upstream-secret" } });
  if (model === "malformed") { res.writeHead(200, { "Content-Type": "application/json" }); return res.end("invalid JSON"); }
  if (model === "slow") await new Promise((resolve) => setTimeout(resolve, 7000));
  const deliverables = ["Invite neighbours to the garden opening.", "Our garden opens Sunday!", "Keep the Sunday date. Add an invitation.", "The garden opens Sunday. Join us!"];
  let output = step === undefined ? "Hello from the model." : deliverables[step];
  if (model === "rag-grounded") output = JSON.stringify({ answer: state.sources[0].excerpt, citations: [state.sources[0].id], found: true });
  if (step > 0 && state.Steps[step - 1].Text !== deliverables[step - 1]) return send(422, { error: "Prior deliverable missing" });
  if (model === "empty") output = "";
  if (model === "oversized" && step === 3) output = "x".repeat(2201);
  return send(200, {
    id: "chatcmpl-simulation", object: "chat.completion", created: 1700000000, model,
    choices: [{ index: 0, message: { role: "assistant", content: output },
      finish_reason: model === "truncated" ? "length" : model === "filtered" ? "content_filter" : "stop" }],
    usage: { prompt_tokens: 20, completion_tokens: 20, total_tokens: 40 }
  });
}).listen(process.env.PORT || 4500);
