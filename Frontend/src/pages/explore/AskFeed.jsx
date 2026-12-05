import { useEffect, useRef, useState } from "react";
import { Link } from "react-router-dom";
import ArrowForwardRounded from "@mui/icons-material/ArrowForwardRounded";
import AutoAwesomeOutlined from "@mui/icons-material/AutoAwesomeOutlined";
import ArticleOutlined from "@mui/icons-material/ArticleOutlined";
import { askFeed, fetchRagStatus } from "../../utils/rag";
import { apiError } from "../../utils/account";
import "./askFeed.css";

const suggestions = ["What are people discussing about AI?", "What resources have people shared for learning .NET?", "What events are coming up?"];

export default function AskFeed() {
  const [status, setStatus] = useState(null);
  const [statusError, setStatusError] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const [question, setQuestion] = useState("");
  const [scope, setScope] = useState("all");
  const [running, setRunning] = useState(false);
  const [error, setError] = useState("");
  const [result, setResult] = useState(null);
  const [answeredQuestion, setAnsweredQuestion] = useState("");
  const active = useRef(null);
  const input = useRef(null);
  useEffect(() => {
    const request = new AbortController();
    setStatusError(false);
    fetchRagStatus(request.signal).then(setStatus).catch(() => { if (!request.signal.aborted) setStatusError(true); });
    return () => request.abort();
  }, [refresh]);
  useEffect(() => () => active.current?.abort(), []);

  const submit = async (event) => {
    event.preventDefault();
    if (active.current || !status?.available || question.trim().length < 3) return;
    const request = new AbortController();
    active.current = request;
    setRunning(true); setError(""); setResult(null);
    const asked = question.trim();
    try {
      const answer = await askFeed(asked, scope, request.signal);
      if (!request.signal.aborted) { setResult(answer); setAnsweredQuestion(asked); }
    } catch (failure) { if (!request.signal.aborted) setError(apiError(failure, "Couldn't search the feed. Please try again.")); }
    finally { if (active.current === request) { active.current = null; setRunning(false); } }
  };
  const cancel = () => { active.current?.abort(); active.current = null; setRunning(false); };

  return <section className="askFeed" aria-labelledby="askFeedTitle">
    <header className="askFeedHeader"><span className="askFeedMark"><AutoAwesomeOutlined /></span><h2 id="askFeedTitle">Ask your feed</h2><p>Find answers in recent posts and comments, with links to the original conversations.</p></header>
    <form className="askFeedForm" onSubmit={submit}>
      <p className="policyMeta">Asking sends your question and relevant public post/comment text to NVIDIA AI. Avoid sensitive information. <Link to="/legal/privacy">Privacy details</Link>.</p>
      <label htmlFor="feedQuestion">What would you like to know?</label>
      <textarea id="feedQuestion" ref={input} value={question} onChange={(event) => setQuestion(event.target.value)} maxLength={1000} rows={3} placeholder="Ask about something your community has shared…" disabled={running} onKeyDown={(event) => {
        if ((event.ctrlKey || event.metaKey) && event.key === "Enter" && !event.nativeEvent.isComposing && !event.repeat) { event.preventDefault(); submit(event); }
      }} />
      <div className="askFeedFormFooter"><label htmlFor="feedScope" className="visually-hidden">Search scope</label><select id="feedScope" value={scope} onChange={(event) => setScope(event.target.value)} disabled={running}><option value="all">Everyone</option><option value="following">People I follow</option></select><span>{question.length}/1000</span><button className="igButton" disabled={!status?.available || running || question.trim().length < 3}>Ask your feed <ArrowForwardRounded fontSize="small" /></button></div>
    </form>
    {(!status?.available || statusError) && <p className="askFeedNotice" role="status">{statusError ? "Couldn't check search availability." : status ? "The search assistant is temporarily unavailable." : "Checking search availability…"}{(status || statusError) && <button type="button" className="igLinkButton" onClick={() => setRefresh((value) => value + 1)}>Check again</button>}</p>}
    {!result && !running && <div className="askFeedSuggestions"><span>Try asking</span>{suggestions.map((suggestion) => <button type="button" key={suggestion} onClick={() => { setQuestion(suggestion); input.current?.focus(); }}>{suggestion}<ArrowForwardRounded fontSize="small" /></button>)}</div>}
    {running && <div className="askFeedProgress" role="status"><AutoAwesomeOutlined /><div><strong>Looking through the conversation…</strong><p>Finding relevant posts and preparing an answer with sources.</p></div><button type="button" className="igLinkButton" onClick={cancel}>Cancel</button></div>}
    {error && <p className="askFeedError" role="alert">{error}</p>}
    {result && <div className="askFeedAnswer" aria-live="polite"><div className="askFeedAnswerLabel"><AutoAwesomeOutlined fontSize="small" /><span>From your community</span></div><h3>{answeredQuestion}</h3><p className="askFeedAnswerText">{result.answer}</p>{result.sources.length > 0 && <><h4>Explore the sources</h4><div className="askFeedSources">{result.sources.map((source, index) => <Link key={source.id} to={source.url} className="askFeedSource"><span className="askFeedSourceNumber">{index + 1}</span><div><strong>{source.author}</strong><p>{source.excerpt}</p><span><ArticleOutlined />{source.commentId ? "View conversation" : "View post"}</span></div><ArrowForwardRounded fontSize="small" /></Link>)}</div></>}<p className="askFeedFootnote">AI can miss details. Check the original posts for the full context.</p></div>}
  </section>;
}
