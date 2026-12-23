document.addEventListener('submit', e => {
  const form = e.target;
  if (form.dataset.confirm && !confirm(form.dataset.confirm)) { e.preventDefault(); return; }
  if (form.method === 'post') setTimeout(() => form.querySelectorAll('button').forEach(b => b.disabled = true));
});
addEventListener('pageshow', e => { if (e.persisted) document.querySelectorAll('button').forEach(b => b.disabled = false); });
