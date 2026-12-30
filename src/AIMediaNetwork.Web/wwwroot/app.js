document.addEventListener('submit', e => {
  const form = e.target;
  if (form.dataset.confirm && !confirm(form.dataset.confirm)) { e.preventDefault(); return; }
  const busy = e.submitter?.dataset.busy;
  if (busy) e.submitter.textContent = busy;
  if (form.method === 'post') setTimeout(() => form.querySelectorAll('button').forEach(b => b.disabled = true));
});
addEventListener('pageshow', e => { if (e.persisted) document.querySelectorAll('button').forEach(b => b.disabled = false); });

document.addEventListener('click', async e => {
  const button = e.target.closest('[data-copy]');
  if (!button) return;
  const field = document.getElementById(button.dataset.copy);
  field.select();
  try { await navigator.clipboard.writeText(field.value); } catch { document.execCommand('copy'); }
  button.textContent = 'Copiado';
});

// Mostra o progresso sem recarregar a página, para não apagar o que a pessoa está a escrever.
const follow = () => {
  const area = document.querySelector('[data-refresh]');
  const seconds = Number(area?.dataset.refresh ?? 0);
  if (!seconds) return;
  setTimeout(async () => {
    try {
      const answer = await fetch(location.href, { headers: { 'X-Progresso': '1' } });
      if (answer.redirected) { location.reload(); return; }
      const fresh = new DOMParser().parseFromString(await answer.text(), 'text/html').getElementById(area.id);
      if (fresh && 'reload' in area.dataset && fresh.dataset.refresh === '0') { location.reload(); return; }
      if (fresh) area.replaceWith(fresh);
    } catch { /* Sem rede: tenta outra vez a seguir. */ }
    follow();
  }, seconds * 1000);
};
follow();
