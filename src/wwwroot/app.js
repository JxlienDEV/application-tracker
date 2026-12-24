// Shows the board and the dialog. All data comes from the API in Server.cs.

const LABELS = {
  planned: 'Planned',
  sent: 'Sent',
  interview: 'Interview',
  offer: 'Offer',
  rejected: 'Rejected',
};

const element = (id) => document.getElementById(id);

// The application that is open in the dialog together with its history, or null for a new one.
let opened = null;
// True while a request that changes something is running, so a double click does not send it twice.
let busy = false;

/** Creates an element. textContent shows its value as plain text, so HTML in a company name has no effect. */
function create(tag, text = '', className = '') {
  const node = document.createElement(tag);
  node.textContent = text;
  node.className = className;
  return node;
}

/** Sends a request to the API and returns the answer. Throws an error with a message for the user. */
async function request(method, path, body) {
  let response;
  try {
    response = await fetch(path, {
      method,
      headers: body ? { 'Content-Type': 'application/json' } : {},
      body: body ? JSON.stringify(body) : undefined,
    });
  } catch {
    throw new Error('The server cannot be reached. Check that it is running and try again.');
  }
  if (response.status === 204) return null;
  // An unexpected server error has no JSON body.
  const answer = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(answer.error ?? `The server reported the error ${response.status}.`);
  return answer;
}

// Board

async function loadBoard() {
  try {
    const [applications, statistics] = await Promise.all([
      request('GET', '/api/applications'),
      request('GET', '/api/statistics'),
    ]);
    element('message').textContent = '';
    element('statistics').textContent = describeStatistics(applications.length, statistics);
    element('waiting').textContent = statistics.waiting.length === 0
      ? ''
      : `No answer for 14 days or more: ${statistics.waiting.join(', ')}.`;
    const columns = Object.keys(LABELS).map((status) => createColumn(status, applications));
    element('board').replaceChildren(...(applications.length > 0 ? columns : []));
  } catch (error) {
    element('message').textContent = error.message;
  }
}

function describeStatistics(total, { counts, averageDaysToAnswer }) {
  if (total === 0) return 'No applications yet. Add the first one, even if it is only planned.';

  const parts = Object.keys(LABELS)
    .filter((status) => counts[status] > 0)
    .map((status) => `${counts[status]} ${status}`);
  const average = averageDaysToAnswer === null
    ? 'No answers yet.'
    : `First answer after ${Number(averageDaysToAnswer.toFixed(1))} days on average.`;
  return `${total} ${total === 1 ? 'application' : 'applications'}: ${parts.join(', ')}. ${average}`;
}

function createColumn(status, applications) {
  const column = create('section');
  column.append(create('h2', LABELS[status]));

  const cards = applications.filter((application) => application.status === status).map(createCard);
  if (cards.length === 0) {
    column.append(create('p', 'None', 'none'));
  } else {
    const list = create('ul');
    list.append(...cards);
    column.append(list);
  }
  return column;
}

function createCard({ id, company, position, city, status, daysSinceChange }) {
  const card = create('button', '', `card ${status}`);
  card.type = 'button';
  card.id = `application-${id}`;
  card.append(create('strong', company), create('span', position));
  if (city) card.append(create('span', city, 'secondary'));
  card.append(create('span', describeDays(daysSinceChange), 'secondary'));
  card.addEventListener('click', () => openApplication(id));

  const item = create('li');
  item.append(card);
  return item;
}

function describeDays(days) {
  if (days === 0) return 'Changed today';
  return days === 1 ? 'Changed 1 day ago' : `Changed ${days} days ago`;
}

// Dialog

async function openApplication(id) {
  try {
    const details = await request('GET', `/api/applications/${id}`);
    element('message').textContent = '';
    openDialog(details);
  } catch (error) {
    // The application may have been deleted in another tab. Loading the board again removes its card.
    await loadBoard();
    focusCard(id);
    element('message').textContent = error.message;
  }
}

function openDialog(details) {
  const application = details?.application;
  const form = element('form');
  form.reset();
  element('dialog-title').textContent = application ? 'Change application' : 'Add application';
  element('form-error').textContent = '';

  if (application) {
    for (const name of ['company', 'position', 'city', 'link', 'notes']) {
      form.elements[name].value = application[name];
    }
  }

  // The server only accepts http and https here, so the link cannot run code.
  const link = application?.link ?? '';
  element('open-link').hidden = link === '';
  element('open-link').href = link;
  element('open-link').textContent = `Open ${link}`;

  element('created').textContent = `Added to this list on ${application?.created}.`;

  element('delete').hidden = !application;
  showConfirmation(false);
  showStatus(details);
  element('dialog').showModal();
}

/** Shows the status and the history. Undo uses it as well, without touching the other fields. */
function showStatus(details) {
  opened = details;
  const history = details?.history ?? [];
  element('history-section').hidden = !details;
  element('history').replaceChildren(...history.map(({ day, status }) => {
    const item = create('li');
    item.append(create('span', day, 'secondary'), create('span', LABELS[status]));
    return item;
  }));
  // The first entry has to stay, because every application needs a status.
  element('undo').hidden = history.length < 2;

  if (details) element('status').value = details.application.status;
  showDay();
}

/** With the current status, the field shows its day to correct it. A new status starts with an empty day. */
function showDay() {
  const day = element('day');
  const isNew = element('status').value !== opened?.application.status;
  if (!isNew) day.value = opened.history.at(-1).day;
  // Only a day that belongs to the current status is required, so this does not clear a day typed for a new one.
  else if (day.required) day.value = '';
  day.required = !isNew;
  element('day-hint').hidden = !isNew;
}

function showConfirmation(visible) {
  element('confirm').hidden = !visible;
  element('buttons').hidden = visible;
}

/** Runs a change. The dialog stays open with everything typed in it if the change fails. */
async function change(action) {
  if (busy) return;
  busy = true;
  element('form-error').textContent = '';
  try {
    await action();
  } catch (error) {
    showConfirmation(false);
    element('form-error').textContent = error.message;
    // On a small screen the end of the dialog is not visible while a field at the top has the focus.
    element('form-error').scrollIntoView({ block: 'nearest' });
  } finally {
    busy = false;
  }
}

async function closeDialog(id) {
  element('dialog').close();
  await loadBoard();
  focusCard(id);
}

/** loadBoard creates all cards again, so the keyboard focus has to be set again as well. */
function focusCard(id) {
  (element(`application-${id}`) ?? element('add')).focus();
}

function save(event) {
  event.preventDefault();
  const input = Object.fromEntries(new FormData(element('form')));
  // An empty date field gives an empty text, but the API expects a day or null.
  input.day = input.day || null;
  change(async () => {
    const { application } = opened
      ? await request('PUT', `/api/applications/${opened.application.id}`, input)
      : await request('POST', '/api/applications', input);
    await closeDialog(application.id);
  });
}

function undo(event) {
  // The second click of a double click would undo another change.
  if (event.detail > 1) return;
  change(async () => {
    showStatus(await request('DELETE', `/api/applications/${opened.application.id}/history/last`));
    // The button is hidden when only one entry is left, and a hidden button cannot keep the focus.
    element('status').focus();
    await loadBoard();
  });
}

element('status').append(...Object.entries(LABELS).map(([status, label]) => new Option(label, status)));
element('status').addEventListener('change', showDay);
element('undo').addEventListener('click', undo);
element('add').addEventListener('click', () => openDialog(null));
element('form').addEventListener('submit', save);
element('cancel').addEventListener('click', () => element('dialog').close());
element('delete').addEventListener('click', () => {
  showConfirmation(true);
  element('keep').focus();
});
element('keep').addEventListener('click', () => {
  showConfirmation(false);
  element('delete').focus();
});
element('confirm-delete').addEventListener('click', () => change(async () => {
  await request('DELETE', `/api/applications/${opened.application.id}`);
  await closeDialog();
}));
// Undo creates the cards again while the dialog is open, so the browser cannot find the old card for the focus.
element('dialog').addEventListener('close', () => focusCard(opened?.application.id));

loadBoard();
