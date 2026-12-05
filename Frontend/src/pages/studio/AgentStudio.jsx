import { useEffect, useRef, useState } from "react";
import { AutoAwesomeRounded } from "@mui/icons-material";
import CreatePostModal from "../../components/createPost/CreatePostModal";
import { fetchAgentWorkflows, runAgentWorkflow } from "../../utils/agents";
import { apiError } from "../../utils/account";
import "./agentStudio.css";

export default function AgentStudio() {
  const [status, setStatus] = useState(null);
  const [statusError, setStatusError] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const [workflow, setWorkflow] = useState("create-post");
  const [brief, setBrief] = useState("");
  const [sourceText, setSourceText] = useState("");
  const [audience, setAudience] = useState("");
  const [tone, setTone] = useState("friendly");
  const [running, setRunning] = useState(false);
  const [error, setError] = useState("");
  const [result, setResult] = useState(null);
  const [draft, setDraft] = useState("");
  const [composing, setComposing] = useState(false);
  const activeRequest = useRef(null);

  useEffect(() => {
    const controller = new AbortController();
    setStatusError(false);
    fetchAgentWorkflows(controller.signal).then(setStatus).catch(() => {
      if (!controller.signal.aborted) setStatusError(true);
    });
    return () => controller.abort();
  }, [refresh]);
  useEffect(() => () => activeRequest.current?.abort(), []);

  const submit = async (event) => {
    event.preventDefault();
    if (activeRequest.current) return;
    const controller = new AbortController();
    activeRequest.current = controller;
    setRunning(true);
    setError("");
    setResult(null);
    setDraft("");
    try {
      const next = await runAgentWorkflow({ workflow, brief: brief.trim(),
        sourceText: workflow === "repurpose-post" ? sourceText.trim() : "",
        audience: audience.trim(), tone }, controller.signal);
      if (!controller.signal.aborted) {
        setResult(next);
        setDraft(next.text);
      }
    } catch (failure) {
      if (!controller.signal.aborted) setError(apiError(failure, "Couldn't prepare your draft. Please try again."));
    } finally {
      if (activeRequest.current === controller) {
        activeRequest.current = null;
        setRunning(false);
      }
    }
  };

  const cancel = () => {
    activeRequest.current?.abort();
    activeRequest.current = null;
    setRunning(false);
  };
  const canRun = status?.configured && brief.trim() &&
    (workflow !== "repurpose-post" || sourceText.trim());

  return (
    <section className="agentStudio" aria-labelledby="agentStudioTitle">
      <header className="agentStudioHeader">
        <AutoAwesomeRounded />
        <div>
          <h2 id="agentStudioTitle">From idea to post</h2>
          <p>Plan, write, review and refine a caption with your creative assistants.</p>
        </div>
        <span className="agentStudioBadge">Writing workspace</span>
      </header>
      {(!status?.configured || statusError) && (
        <p className="agentStudioNotice" role="status">
          {statusError ? "Couldn't check writing availability." : status ? "Writing assistants aren't available yet." : "Checking writing availability..."}
          {(status || statusError) && <button type="button" className="igLinkButton" onClick={() => setRefresh((n) => n + 1)}>Check again</button>}
        </p>
      )}
      <div className="agentStudioGrid">
        <form onSubmit={submit}>
          <p className="policyMeta">Your brief and source text are sent to NVIDIA AI to prepare a draft. Avoid personal or sensitive information. Review the result before sharing.</p>
          <fieldset disabled={running}>
            <label htmlFor="agentWorkflow">What would you like to do?</label>
            <select id="agentWorkflow" value={workflow} onChange={(e) => setWorkflow(e.target.value)}>
              <option value="create-post">Create a post from an idea</option>
              <option value="repurpose-post">Repurpose existing text</option>
            </select>
            <label htmlFor="agentBrief">Your brief</label>
            <textarea id="agentBrief" required maxLength={2000} value={brief} onChange={(e) => setBrief(e.target.value)}
              placeholder="What do you want to share, and what should readers take away?" />
            {workflow === "repurpose-post" && <>
              <label htmlFor="agentSource">Original text</label>
              <textarea id="agentSource" required maxLength={6000} value={sourceText} onChange={(e) => setSourceText(e.target.value)}
                placeholder="Paste the text you want to turn into a post" />
            </>}
            <label htmlFor="agentAudience">Audience <small>(optional)</small></label>
            <input id="agentAudience" maxLength={200} value={audience} onChange={(e) => setAudience(e.target.value)} placeholder="Who are you writing for?" />
            <label htmlFor="agentTone">Tone</label>
            <select id="agentTone" value={tone} onChange={(e) => setTone(e.target.value)}>
              <option value="friendly">Friendly</option>
              <option value="professional">Professional</option>
              <option value="playful">Playful</option>
            </select>
            <button className="studioGenerate" type="submit" disabled={!canRun || running}>
              <AutoAwesomeRounded /> {running ? "Preparing your draft..." : "Prepare draft"}
            </button>
          </fieldset>
          {running && <div className="agentStudioProgress" role="status">
            <span>Planning → Writing → Reviewing → Refining. This may take a minute.</span>
            <button type="button" className="igLinkButton" onClick={cancel}>Cancel</button>
          </div>}
          {error && <p className="agentStudioNotice" role="alert">{error}</p>}
        </form>
        <div className="agentStudioOutput" aria-live="polite">
          {result ? <>
            <label htmlFor="agentDraft">Your draft</label>
            <textarea id="agentDraft" maxLength={2200} value={draft} onChange={(e) => setDraft(e.target.value)} />
            <p className="agentStudioHint">{draft.length}/2200 · Check the facts and make it yours before sharing.</p>
            {result.warnings?.length > 0 && <ul className="agentStudioWarnings" aria-label="Suggestions for this draft">
              {result.warnings.map((warning) => <li key={warning}>{warning}</li>)}
            </ul>}
            <button type="button" className="studioGenerate" disabled={!draft.trim()} onClick={() => setComposing(true)}>Open in post composer</button>
            <details className="agentStudioSteps">
              <summary>View the plan and review</summary>
              {result.steps.map((step) => <div key={step.agent}><h3>{step.agent}</h3><p>{step.text}</p></div>)}
            </details>
          </> : <div className="agentStudioEmpty">
            <AutoAwesomeRounded />
            <h3>A little help finding the words</h3>
            <p>Your editable draft will appear here. You choose when to share it.</p>
          </div>}
        </div>
      </div>
      {composing && <CreatePostModal initialCaption={draft} onClose={() => setComposing(false)} />}
    </section>
  );
}
