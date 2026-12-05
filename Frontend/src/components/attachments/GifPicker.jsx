import { useEffect, useRef, useState } from "react";
import axios from "axios";
import AnimatedModal from "../modal/AnimatedModal";
import { createGiphyClient } from "../../utils/giphy.mjs";
import { getApiUrl } from "../../utils/api";
import { moveFocusWithKey } from "../../utils/keyboard";
import "./gifPicker.css";
import { usePrivacy } from "../../utils/privacy";
import { usePrivacyConfig } from "../privacy/PrivacyProvider";
import { ExternalMediaNotice } from "../privacy/PrivacyControls";

export default function GifPicker(props) {
  const preferences = usePrivacy();
  const config = usePrivacyConfig();
  if (config.loaded && !config.isMinor && preferences.externalMedia) return <EnabledGifPicker {...props} />;
  return <AnimatedModal onClose={props.onClose} label="Choose a GIF" className="gifPicker"><h2>GIF privacy choices</h2><ExternalMediaNotice label="GIPHY search" /><button type="button" className="igLinkButton" onClick={() => { props.onUpload(); props.onClose(); }}>Upload your own GIF</button></AnimatedModal>;
}

function EnabledGifPicker({ onSelect, onClose, onUpload }) {
  const [client, setClient] = useState(null);
  const [query, setQuery] = useState("");
  const [gifs, setGifs] = useState([]);
  const [nextOffset, setNextOffset] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [retry, setRetry] = useState(0);
  const requestRef = useRef(null);
  const version = useRef(0);
  const gridRef = useRef(null);

  useEffect(() => {
    const request = new AbortController();
    axios.get(getApiUrl("/api/Gifs/config"), { signal: request.signal }).then(({ data }) => {
      if (request.signal.aborted) return;
      if (!data.enabled || !data.apiKey) throw new Error("GIF search is currently unavailable. You can upload a GIF instead.");
      setClient(createGiphyClient(data.apiKey));
    }).catch((error) => {
      if (!request.signal.aborted) { setError(error.message || "GIF search is unavailable."); setLoading(false); }
    });
    return () => request.abort();
  }, [retry]);

  useEffect(() => {
    if (!client) return;
    const request = new AbortController();
    requestRef.current?.abort();
    requestRef.current = request;
    const current = ++version.current;
    setGifs([]); setNextOffset(null); setError(""); setLoading(true);
    const timer = setTimeout(async () => {
      try {
        const result = await (query.trim() ? client.search(query, 0, request.signal) : client.trending(0, request.signal));
        if (request.signal.aborted || current !== version.current) return;
        setGifs(result.gifs); setNextOffset(result.nextOffset);
      } catch (error) { if (!request.signal.aborted && current === version.current) setError(error.message || "GIF search is unavailable."); }
      finally { if (!request.signal.aborted && current === version.current) setLoading(false); }
    }, query ? 350 : 0);
    return () => { clearTimeout(timer); request.abort(); };
  }, [client, query]);

  const loadMore = async () => {
    if (loading || nextOffset === null) return;
    const current = version.current;
    const request = new AbortController();
    requestRef.current = request;
    setLoading(true); setError("");
    try {
      const result = await (query.trim() ? client.search(query, nextOffset, request.signal) : client.trending(nextOffset, request.signal));
      if (request.signal.aborted || current !== version.current) return;
      setGifs((previous) => [...previous, ...result.gifs]); setNextOffset(result.nextOffset);
    } catch (error) { if (!request.signal.aborted && current === version.current) setError(error.message || "GIF search is unavailable."); }
    finally { if (!request.signal.aborted && current === version.current) setLoading(false); }
  };
  useEffect(() => () => requestRef.current?.abort(), []);

  return <AnimatedModal onClose={onClose} label="Choose a GIF" className="gifPicker">
    {(close) => <>
      <header><div><h2>Say it with a GIF</h2><p>Find the perfect reaction for your comment.</p></div></header>
      <input autoFocus type="search" aria-label="Search GIFs" placeholder="Search GIPHY" value={query} maxLength={50} disabled={!client} onChange={(event) => setQuery(event.target.value)} onKeyDown={(event) => { if (event.key === "ArrowDown") { event.preventDefault(); gridRef.current?.querySelector("button")?.focus(); } }} />
      <div className="gifPickerResults" aria-busy={loading}>
        <h3>{query.trim() ? `Results for “${query}”` : "Trending GIFs"}</h3>
        <div className="gifPickerGrid" ref={gridRef} onKeyDown={(event) => moveFocusWithKey(event, "button", 2)}>
          {gifs.map((gif, index) => <button key={`${gif.id}-${index}`} type="button" aria-label={`Select ${gif.title}`} onClick={() => { onSelect(gif); close(); }}><img src={gif.previewUrl} alt={gif.title} loading="lazy" width={gif.width} height={gif.height} /><span>{gif.title}</span></button>)}
        </div>
        {loading && <p role="status" className="gifPickerStatus">Finding GIFs…</p>}
        {!loading && !error && !gifs.length && <p role="status" className="gifPickerStatus">No GIFs found. Try another search.</p>}
        {error && <div className="gifPickerStatus" role="alert"><p>{error}</p><button type="button" className="igLinkButton" onClick={() => { setError(""); setLoading(true); setRetry((value) => value + 1); }}>Try again</button></div>}
        {nextOffset !== null && !error && <button type="button" className="igLinkButton gifLoadMore" disabled={loading} onClick={loadMore}>Load more GIFs</button>}
      </div>
      <footer><button type="button" className="igLinkButton" onClick={() => { onUpload(); close(); }}>Upload your own GIF</button><a className="gifAttribution" href="https://giphy.com/" target="_blank" rel="noopener noreferrer">Powered by <b>GIPHY</b></a></footer>
    </>}
  </AnimatedModal>;
}
