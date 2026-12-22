// "Report a problem": what the player writes, with a picture of the window as it was and the end of the log. It becomes
// a support ticket on ARAM Tracker.
import { html } from './dom.js';
import { icon } from './icons.js';

export function report(ui) {
    const r = ui.report;
    if (!r) return '';

    return html`
        <div class="over" data-key="report">
            <button type="button" class="backdrop" data-do="closeReport" aria-label="Close"></button>
            ${r.done ? html`
                <section class="report done">
                    <h2>Thank you.</h2>
                    <p>${r.kind === 'idea' ? 'We read every idea.' : 'We\'ll look at it.'} The answer comes to your bell on ARAM Tracker.</p>
                    <button type="button" class="button primary" data-do="closeReport">Close</button>
                </section>` : html`
                <form class="report" data-form="report">
                    <header>
                        <h2>Tell us.</h2>
                        <div class="tabs small">${[['bug', 'Something broke'], ['idea', 'An idea']].map(([kind, label]) => html`<button type="button" class="${r.kind === kind ? 'on' : ''}" data-do="reportKind" data-kind="${kind}">${label}</button>`)}</div>
                    </header>
                    <textarea id="report-text" rows="5" maxlength="1500" placeholder="${r.kind === 'idea' ? 'What would make it better?' : 'What happened, and what did you expect?'}" aria-label="What you want to say"></textarea>
                    ${r.picture ? html`
                        <label class="setting">
                            <img class="shot${r.withPicture ? '' : ' out'}" src="${r.picture}" alt="The window as it was">
                            <span><b>Add this picture</b><small>The window as it was when you pressed the button.</small></span>
                            <input type="checkbox" role="switch" data-report="withPicture" ${r.withPicture ? html`checked` : ''}><i class="switch"></i>
                        </label>` : ''}
                    <label class="setting">
                        <span><b>Add the log</b><small>What the app did lately. No passwords, keys or player names.</small></span>
                        <input type="checkbox" role="switch" data-report="withLog" ${r.withLog ? html`checked` : ''}><i class="switch"></i>
                    </label>
                    ${r.error ? html`<p class="error">${r.error}</p>` : ''}
                    <p class="actions">
                        <button type="submit" class="button primary" ${r.busy ? html`disabled` : ''}>${r.busy ? 'Sending' : 'Send'}</button>
                        <button type="button" class="button" data-do="closeReport">Cancel</button>
                        <button type="button" class="button quiet" data-do="openLogs">${icon('magnifying-glass')}See the log</button>
                    </p>
                </form>`}
        </div>`;
}
