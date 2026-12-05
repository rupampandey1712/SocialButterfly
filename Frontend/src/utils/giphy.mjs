// GIPHY API and media requests must go directly from the browser to GIPHY.
// Keep media URLs intact and ephemeral; comments persist only the provider's GIF ID.
export function createGiphyClient(apiKey, { baseUrl = "https://api.giphy.com/v1/gifs/", request = globalThis.fetch } = {}) {
  const page = async (kind, query, offset = 0, signal) => {
    const url = new URL(kind, baseUrl);
    url.search = new URLSearchParams({ api_key: apiKey, rating: "g", limit: "24", offset: String(offset), ...(query ? { q: query } : {}) });
    const controller = new AbortController();
    const abort = () => controller.abort();
    if (signal?.aborted) abort();
    signal?.addEventListener("abort", abort, { once: true });
    const timer = setTimeout(abort, 10000);
    try {
      const response = await request(url, { signal: controller.signal, credentials: "omit", cache: "no-store", referrerPolicy: "no-referrer" });
      if (!response.ok) throw new Error(response.status === 429 ? "GIF search is busy. Please try again shortly." : "GIF search is unavailable. Please try again.");
      const body = await response.json();
      if (!Array.isArray(body.data)) throw new Error("GIF search returned an invalid response. Please try again.");
      const gifs = body.data.map((gif) => {
        const image = gif.images?.fixed_width || gif.images?.original;
        const media = new URL(image?.url);
        if (!/^[A-Za-z0-9]{1,64}$/.test(gif.id) || media.protocol !== "https:" || !/^(media\d*|i)\.giphy\.com$/.test(media.hostname)) throw new Error("GIF search returned an invalid response. Please try again.");
        return { id: gif.id, title: gif.alt_text || gif.title || "Animated GIF", previewUrl: image.url, width: Number(image.width) || 200, height: Number(image.height) || 150 };
      });
      const next = offset + (Number(body.pagination?.count) || gifs.length);
      return { gifs, nextOffset: gifs.length && next > offset && next <= 499 && next < Number(body.pagination?.total_count) ? next : null };
    } catch (error) {
      if (controller.signal.aborted && !signal?.aborted) throw new Error("GIF search took too long. Please try again.");
      throw error;
    } finally {
      clearTimeout(timer);
      signal?.removeEventListener("abort", abort);
    }
  };
  return {
    trending: (offset, signal) => page("trending", "", offset, signal),
    search: (query, offset, signal) => page("search", query, offset, signal),
  };
}
