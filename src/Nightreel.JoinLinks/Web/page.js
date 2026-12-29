// The owner's page in Jellyfin's dashboard. Everything that came from a person (names, devices) is set as text, never as HTML.
const PLUGIN = '6f0c0f0e-5f0b-4d0e-9b43-3b0f6a1c7d52';
const WHY = {
  address: 'First save the address of this server, below under Settings.',
  person: 'A link cannot be made for this account.',
  long: 'The address of this server is too long for a link.',
  used: 'Too late to cancel: the link was used already. The list shows on which device. To sign it out, remove it under Dashboard, Devices.',
  file: 'The file with the links cannot be read or written. Jellyfin\'s log says why (Dashboard, Logs).',
  busy: 'Somebody is using this link right now. Look at the list again in a moment.',
  many: 'There are too many open links. Cancel some first.',
};

const api = (type, path, data) => ApiClient.ajax({
  type,
  url: ApiClient.getUrl('JoinLinks/v1/' + path),
  dataType: type === 'DELETE' ? undefined : 'json',
  contentType: data ? 'application/json' : undefined,
  data: data ? JSON.stringify(data) : undefined,
});

const when = (iso) => new Date(iso).toLocaleString();

function el(tag, text, className) {
  const e = document.createElement(tag);
  if (text) e.textContent = text;
  if (className) e.className = className;
  return e;
}

/** Our own page of this plugin that draws a square; asked once. */
let square = null;
function squares() {
  if (!square) {
    square = new Promise((done, failed) => {
      const s = document.createElement('script');
      s.src = ApiClient.getUrl('web/configurationpage', { name: 'JoinLinksQr.js' });
      s.onload = () => done(window.qrcode);
      s.onerror = failed;
      document.head.appendChild(s);
    });
  }
  return square;
}

function draw(box, link) {
  box.textContent = '';
  squares().then((qrcode) => {
    const qr = qrcode(0, 'M');
    qr.addData(link);
    qr.make();
    const n = qr.getModuleCount();
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = (n + 8) * 5;
    canvas.setAttribute('role', 'img');
    canvas.setAttribute('aria-label', 'The link as a square to scan');
    const c = canvas.getContext('2d');
    c.fillStyle = '#fff';
    c.fillRect(0, 0, canvas.width, canvas.height);
    c.fillStyle = '#000';
    for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) if (qr.isDark(y, x)) c.fillRect((x + 4) * 5, (y + 4) * 5, 5, 5);
    box.appendChild(canvas);
  }, () => { /* the link itself is there */ });
}

export default function (view) {
  const $ = (q) => view.querySelector(q);
  let people = [];

  const say = (text) => { $('.jl-status').textContent = text; };
  const forget = () => {
    $('.jl-made').hidden = true;
    $('#jlLink').value = '';
    $('.jl-square').textContent = '';
  };
  const why = (error) => {
    const known = (reason) => say(WHY[reason] || 'That did not work. Try again.');
    if (error && typeof error.json === 'function') error.json().then((r) => known(r.reason), () => known(''));
    else known('');
  };
  const picked = () => people.find((p) => p.id === $('#jlPerson').value);
  const warn = () => {
    const p = picked();
    $('.jl-nopass').hidden = !p || p.hasPassword;
  };

  function showPeople() {
    return api('GET', 'people').then((all) => {
      const before = $('#jlPerson').value;
      people = all;
      $('#jlPerson').textContent = '';
      for (const p of all) {
        const o = el('option', p.name);
        o.value = p.id;
        $('#jlPerson').appendChild(o);
      }
      if (all.some((p) => p.id === before)) $('#jlPerson').value = before;
      if (!all.length) say('There is nobody to make a link for yet. Add a person under Dashboard, Users.');
      warn();
    });
  }

  function showLinks() {
    return api('GET', 'links').then((all) => {
      const list = $('.jl-list');
      list.textContent = '';
      if (!all.length) list.appendChild(el('p', 'No links yet.'));
      for (const l of all) {
        const row = el('div', '', 'listItem listItem-border');
        const body = el('div', '', 'listItemBody two-line');
        const state = {
          open: 'Not used yet. Works until ' + when(l.ends),
          used: 'Used ' + when(l.used) + ' on a device called ' + l.device,
          ended: 'Ended ' + when(l.ends) + ', not used',
          cancelled: 'Cancelled',
        }[l.state];
        body.append(el('h3', l.person, 'listItemBodyText'), el('div', state, 'listItemBodyText secondary'));
        row.appendChild(body);
        if (l.state === 'open') {
          const cancel = el('button', 'Cancel', 'raised emby-button');
          cancel.type = 'button';
          cancel.setAttribute('aria-label', 'Cancel the link for ' + l.person);
          cancel.addEventListener('click', () => {
            cancel.disabled = true;
            // (The link on screen may be this one.)
            api('DELETE', 'links/' + l.id).then(() => { forget(); say('The link for ' + l.person + ' is cancelled.'); return showLinks(); }).catch((e) => { why(e); return showLinks(); }).catch(() => {});
          });
          row.appendChild(cancel);
        }
        list.appendChild(row);
      }
      if (all.some((l) => l.state === 'used')) list.appendChild(el('p', 'To sign a device out again, remove it under Dashboard, Devices.', 'fieldDescription'));
    });
  }

  const showSettings = () => ApiClient.getPluginConfiguration(PLUGIN).then((c) => {
    $('#jlAddress').value = c.ServerAddress || (location.protocol === 'https:' ? ApiClient.serverAddress() : '');
    $('#jlPageUrl').value = c.LinkPage;
  });

  view.addEventListener('viewshow', () => { say(''); forget(); showPeople().catch(why); showLinks().catch(why); showSettings().catch(why); });
  view.addEventListener('viewhide', forget);
  $('#jlPerson').addEventListener('change', warn);

  $('.jl-make').addEventListener('submit', (e) => {
    e.preventDefault();
    const p = picked();
    if (!p) return;
    const button = $('.jl-make button');
    button.disabled = true;
    say('');
    forget();
    api('POST', 'links', { userId: p.id, hours: Number($('#jlHours').value) }).then((made) => {
      $('.jl-for').textContent = 'The link for ' + p.name;
      $('#jlLink').value = made.link;
      draw($('.jl-square'), made.link);
      $('.jl-made').hidden = false;
      showPeople().catch(() => {});
      return showLinks();
    }).catch(why).then(() => { button.disabled = false; });
  });

  $('.jl-copy').addEventListener('click', () => {
    const input = $('#jlLink');
    input.select();
    // (navigator.clipboard is missing on a plain http address.)
    const old = () => { say(document.execCommand('copy') ? 'Copied.' : 'Copy it by hand.'); };
    if (navigator.clipboard) navigator.clipboard.writeText(input.value).then(() => say('Copied.'), old);
    else old();
  });

  $('.jl-settings').addEventListener('submit', (e) => {
    e.preventDefault();
    ApiClient.getPluginConfiguration(PLUGIN).then((c) => {
      c.ServerAddress = $('#jlAddress').value.trim();
      c.LinkPage = $('#jlPageUrl').value.trim();
      return ApiClient.updatePluginConfiguration(PLUGIN, c);
    }).then((r) => Dashboard.processPluginConfigurationUpdateResult(r)).catch(why);
  });
}
