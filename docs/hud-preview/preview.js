const get = id => document.getElementById(id);
const copy = {
  ru: {
    preview: 'Предпросмотр HUD', role: 'Роль', scene: 'Сценарий', language: 'Язык',
    resolution: 'Разрешение', restart: 'Повторить', player: 'Игрок', admin: 'Администратор',
    scenes: {
      waiting: 'Вызов на проверку', urgent: 'Последние 15 секунд', invalid: 'Пустая команда',
      sent: 'Контакт отправлен', done: 'Проверка завершена', start: '!check · Вызов', finish: '!uncheck · Завершение'
    },
    heading: 'Вас вызвали на проверку',
    instruction: 'Выберите сервис и отправьте ник или ссылку в чат.',
    usernameHint: 'Допишите свой ник в чате.', linkHint: 'Вставьте ссылку на встречу в чат.',
    invalid: 'После !contact укажите ник или ссылку.',
    command: '!contact @ваш_ник',
    services: 'Сервисы для связи', telemost: 'Яндекс Телемост', other: 'Другой сервис', empty: 'Нет игроков на проверке.',
    warning: 'При выходе или пропуске срока — бан',
    expired: 'Время вышло',
    start: 'Кого вызвать на проверку?', finish: 'Чью проверку завершить?',
    confirmStart: 'Вызвать на проверку?', confirmFinish: 'Завершить проверку?',
    actionStart: 'Вызвать', actionFinish: 'Завершить',
    started: 'Вызов отправлен игроку', finished: 'Проверка завершена для игрока',
    states: { waiting: 'Ждём контакт', sent: 'Контакт получен' },
    chat: 'Чат', send: 'Отправить', chatToggle: 'Показать чат', close: 'Закрыть',
    previous: 'Назад', next: 'Дальше', back: 'К списку', page: 'Страница',
    playerGuide: 'Попробуйте !contact в чате. Контакт никуда не отправляется.',
    adminGuide: 'Выберите игрока и подтвердите действие.',
    sentNotice: 'Контакт отправлен, ожидайте вызова в указанном сервисе',
    serviceLabel: 'Сервис', contactLabel: 'Контакт',
    contactFrom: 'Контакт от игрока', allowed: 'Попробуйте команду !contact.'
  },
  en: {
    preview: 'HUD preview', role: 'Role', scene: 'Scenario', language: 'Language',
    resolution: 'Resolution', restart: 'Replay', player: 'Player', admin: 'Administrator',
    scenes: {
      waiting: 'Check request', urgent: 'Last 15 seconds', invalid: 'Empty command',
      sent: 'Contact sent', done: 'Check complete', start: '!check · Start', finish: '!uncheck · Finish'
    },
    heading: 'You’ve been called for a check',
    instruction: 'Choose a service and send your username or link in chat.',
    usernameHint: 'Add your username in chat.', linkHint: 'Paste your meeting link into chat.',
    invalid: 'Add a username or meeting link after !contact.',
    command: '!contact @your_name',
    services: 'Contact services', telemost: 'Yandex Telemost', other: 'Other service', empty: 'No players are being checked.',
    warning: 'Leaving or missing the deadline results in a ban',
    expired: 'Time is up',
    start: 'Who should be checked?', finish: 'Whose check should end?',
    confirmStart: 'Call this player for a check?', confirmFinish: 'End this player’s check?',
    actionStart: 'Start check', actionFinish: 'End check',
    started: 'Check requested for', finished: 'Check completed for',
    states: { waiting: 'Waiting for contact', sent: 'Contact received' },
    chat: 'Chat', send: 'Send', chatToggle: 'Show chat', close: 'Close',
    previous: 'Previous', next: 'Next', back: 'Back to list', page: 'Page',
    playerGuide: 'Try !contact in chat. Your contact stays in this preview.',
    adminGuide: 'Choose a player and confirm the action.',
    sentNotice: 'Contact sent. Wait for a call on the service you chose.',
    serviceLabel: 'Service', contactLabel: 'Contact',
    contactFrom: 'Contact from', allowed: 'Try the !contact command.'
  }
};

const roster = [
  { name: 'nightfall', status: 'waiting' },
  { name: 'moonrise', status: 'sent', contact: { service: 'Telegram', value: '@moonrise_demo' } },
  { name: 'pixelwave' },
  { name: 'TwentyOneCharactersAndAnotherVeryLongNickname' },
  { name: 'sova' },
  { name: 'juniper' },
  { name: 'north' },
  { name: 'suede' },
  { name: 'horizon' }
];
const scenarios = {
  player: ['waiting', 'urgent', 'invalid', 'sent', 'done'],
  admin: ['start', 'finish']
};
const serviceOptions = [
  { title: 'Telegram', prefix: 'Telegram', hint: 'usernameHint' },
  { title: 'Discord', prefix: 'Discord', hint: 'usernameHint' },
  { title: 'Google Meet', prefix: 'Google Meet', hint: 'linkHint' },
  { key: 'telemost', prefix: 'Яндекс Телемост', hint: 'linkHint' },
  { key: 'other', prefix: '', hint: 'invalid' }
];
const pageSize = 6;
let language = 'ru';
let role = 'player';
let scenario = 'waiting';
let pageIndex = 0;
let target = null;
let remaining = 119;
let countdown;
let hideNotice;
const previewPlayer = roster[0];
let selectedService = null;

const t = () => copy[language];
const label = (id, value) => { get(id).textContent = value; };

function setOptions() {
  get('scene').replaceChildren(...scenarios[role].map(value => new Option(t().scenes[value], value)));
  get('scene').value = scenario;
}

function localize() {
  document.documentElement.lang = language;
  document.title = 'CheckCheats — ' + t().preview;
  const labels = {
    'preview-label': 'preview', 'role-label': 'role', 'scene-label': 'scene',
    'language-label': 'language', 'size-label': 'resolution', restart: 'restart',
    'chat-label': 'chat', 'chat-toggle-label': 'chatToggle', send: 'send',
    previous: 'previous', next: 'next', back: 'back',
    'service-label': 'serviceLabel', 'contact-label': 'contactLabel'
  };
  Object.entries(labels).forEach(([id, key]) => label(id, t()[key]));
  get('role').options[0].textContent = t().player;
  get('role').options[1].textContent = t().admin;
  get('close').setAttribute('aria-label', t().close);
  get('message').placeholder = t().command;
}

function sizeFrame() {
  const [width, height] = get('size').value.split('x').map(Number);
  const scale = Math.min(document.querySelector('main').clientWidth / width, 1080 / height, 1);
  Object.assign(get('game').style, {
    width: width + 'px', height: height + 'px', transform: 'scale(' + scale + ')'
  });
  get('frame').style.width = width * scale + 'px';
  get('frame').style.height = height * scale + 'px';
}

function renderClock() {
  label('clock', [Math.floor(remaining / 60), remaining % 60]
    .map(part => String(part).padStart(2, '0')).join(':'));
  get('clock').classList.toggle('urgent', remaining <= 15);
}

function showNotice(message, persistent = false) {
  clearInterval(countdown);
  clearTimeout(hideNotice);
  const card = get('player-card');
  card.classList.add('notice');
  card.hidden = false;
  get('instructions').hidden = true;
  get('clock').hidden = true;
  label('player-title', message);
  if (!persistent) hideNotice = setTimeout(() => { card.hidden = true; }, 3000);
}

function renderServices() {
  const group = get('services');
  group.setAttribute('aria-label', t().services);
  group.replaceChildren(...serviceOptions.map(service => {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'button service';
    button.textContent = service.title || t()[service.key];
    button.setAttribute('aria-pressed', 'false');
    button.addEventListener('click', () => {
      selectedService = service;
      for (const option of group.children) option.setAttribute('aria-pressed', String(option === button));
      label('instruction', t()[service.hint]);
      get('instruction').classList.remove('invalid');
      get('chat-toggle').checked = true;
      get('chat').hidden = false;
      const message = get('message');
      const prefix = service.key === 'telemost' ? t().telemost : service.prefix;
      message.value = prefix ? '!contact ' + prefix + ' ' : '!contact ';
      message.focus();
      message.setSelectionRange(message.value.length, message.value.length);
    });
    return button;
  }));
}

function startPlayer() {
  const card = get('player-card');
  if (scenario === 'sent' || scenario === 'done') {
    const sent = scenario === 'sent';
    showNotice(sent ? t().sentNotice : t().scenes.done, sent);
    return;
  }
  remaining = scenario === 'urgent' ? 15 : 119;
  card.classList.remove('notice');
  card.hidden = false;
  get('instructions').hidden = false;
  get('clock').hidden = false;
  label('player-title', t().heading);
  label('instruction', scenario === 'invalid' ? t().invalid : t().instruction);
  get('instruction').classList.toggle('invalid', scenario === 'invalid');
  label('command', t().command);
  renderServices();
  label('warning', t().warning);
  renderClock();
  countdown = setInterval(() => {
    remaining -= 1;
    renderClock();
    if (remaining === 0) showNotice(t().expired);
  }, 1000);
}

function privateReply(message) {
  label('private-reply', message);
  get('private-reply').hidden = !get('chat-toggle').checked;
}

function renderAdmin() {
  const finishing = scenario === 'finish';
  const candidates = finishing ? roster.filter(player => player.status) : roster;
  const pageCount = Math.ceil(candidates.length / pageSize);
  const empty = candidates.length === 0;
  pageIndex = Math.min(pageIndex, Math.max(0, pageCount - 1));
  label('admin-title', target ? (finishing ? t().confirmFinish : t().confirmStart) : t()[scenario]);
  get('confirmation').hidden = !target;
  get('players').hidden = Boolean(target);
  get('pagination').hidden = Boolean(target) || pageCount <= 1;
  get('empty').hidden = Boolean(target) || !empty;
  label('empty', t().empty);
  if (target) {
    label('target', target.name);
    const contact = finishing ? target.contact : null;
    get('target-contact').hidden = !contact;
    if (contact) {
      label('target-service', contact.service || t().other);
      label('target-value', contact.value);
    }
    label('confirm', finishing ? t().actionFinish : t().actionStart);
    get('confirm').focus();
    return;
  }
  const rows = candidates.slice(pageIndex * pageSize, (pageIndex + 1) * pageSize).map(player => {
    const row = document.createElement('li');
    const button = document.createElement('button');
    const name = document.createElement('span');
    const status = document.createElement('span');
    button.type = 'button';
    button.className = 'button player-row';
    name.className = 'player-name';
    name.title = name.textContent = player.name;
    status.className = 'status ' + (player.status || '');
    status.textContent = t().states[player.status] || '';
    button.append(name, status);
    button.addEventListener('click', () => { target = player; renderAdmin(); });
    row.append(button);
    return row;
  });
  get('players').replaceChildren(...rows);
  get('previous').disabled = pageIndex === 0;
  get('next').disabled = pageIndex + 1 === pageCount;
  label('page', t().page + ' ' + (pageIndex + 1) + ' / ' + pageCount);
}

function replay() {
  clearInterval(countdown);
  clearTimeout(hideNotice);
  get('private-reply').hidden = true;
  label('private-reply', '');
  get('player-card').hidden = true;
  get('admin-card').hidden = role !== 'admin';
  get('message').value = '';
  selectedService = null;
  label('guide', role === 'player' ? t().playerGuide : t().adminGuide);
  if (role === 'player') {
    startPlayer();
  } else {
    pageIndex = 0;
    target = null;
    renderAdmin();
    const sender = previewPlayer.contact ? previewPlayer : roster.find(player => player.contact);
    if (sender) {
      const { service, value } = sender.contact;
      privateReply(t().contactFrom + ' ' + sender.name + ' · ' + (service || t().other) + ' · ' + value);
    }
  }
}

function closeAdmin() {
  get('admin-card').hidden = true;
  get('restart').focus();
}

get('role').addEventListener('change', event => {
  role = event.target.value;
  scenario = role === 'player'
    ? (previewPlayer.finished ? 'done' : previewPlayer.contact ? 'sent' : 'waiting')
    : 'start';
  setOptions();
  replay();
});
get('scene').addEventListener('change', event => { scenario = event.target.value; replay(); });
get('language').addEventListener('change', event => {
  language = event.target.value;
  localize();
  setOptions();
  replay();
});
get('size').addEventListener('change', sizeFrame);
get('restart').addEventListener('click', replay);
get('chat-toggle').addEventListener('change', event => {
  get('chat').hidden = !event.target.checked;
  get('private-reply').hidden = !event.target.checked || !get('private-reply').textContent;
});
get('chat').addEventListener('submit', event => {
  event.preventDefault();
  const match = get('message').value.trim().match(/^!contact(?:\s+(.*))?$/i);
  get('message').value = '';
  if (role !== 'player' || !match) {
    privateReply(t().allowed);
    return;
  }
  const selectedPrefix = selectedService?.key === 'telemost' ? t().telemost : selectedService?.prefix;
  if (!match[1] || (selectedPrefix && match[1] === selectedPrefix)) {
    if (selectedService) get('message').value = selectedPrefix ? '!contact ' + selectedPrefix + ' ' : '!contact ';
    if (!get('instructions').hidden && !get('player-card').hidden) {
      label('instruction', t().invalid);
      get('instruction').classList.add('invalid');
    } else {
      privateReply(t().invalid);
    }
    return;
  }
  const value = match[1].trim();
  const candidates = serviceOptions.flatMap(service => service.key === 'telemost'
    ? [copy.ru.telemost, copy.en.telemost]
    : service.prefix ? [service.prefix] : []);
  const service = candidates.find(name => value.toLowerCase().startsWith(name.toLowerCase() + ' '));
  previewPlayer.status = 'sent';
  previewPlayer.contact = { service, value: service ? value.slice(service.length).trim() : value };
  scenario = 'sent';
  get('scene').value = scenario;
  showNotice(t().sentNotice, true);
});
get('close').addEventListener('click', closeAdmin);
get('back').addEventListener('click', () => {
  const selected = target.name;
  target = null;
  renderAdmin();
  [...get('players').querySelectorAll('button')]
    .find(button => button.querySelector('.player-name').textContent === selected)?.focus();
});
get('previous').addEventListener('click', () => { pageIndex -= 1; renderAdmin(); });
get('next').addEventListener('click', () => { pageIndex += 1; renderAdmin(); });
get('confirm').addEventListener('click', () => {
  const finishing = scenario === 'finish';
  target.status = finishing ? undefined : 'waiting';
  delete target.contact;
  if (finishing && target === previewPlayer) previewPlayer.finished = true;
  if (!finishing && target === previewPlayer) previewPlayer.finished = false;
  privateReply((finishing ? t().finished : t().started) + ' «' + target.name + '»');
  closeAdmin();
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && role === 'admin' && !get('admin-card').hidden) closeAdmin();
});
window.addEventListener('resize', sizeFrame);

localize();
setOptions();
sizeFrame();
replay();
