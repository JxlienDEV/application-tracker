// Shows the board and the dialog. All data comes from the API in Server.cs.

const LABELS = {
  planned: 'Planned',
  sent: 'Sent',
  interview: 'Interview',
  offer: 'Offer',
  rejected: 'Rejected',
};

const element = (id) => document.getElementById(id);

// The application that is open in the dialog, or null for a new one.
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
    const { application, history } = await request('GET', `/api/applications/${id}`);
    openDialog(application, history);
  } catch (error) {
    element('message').textContent = error.message;
  }
}

function openDialog(application, history) {
  opened = application;
  const form = element('form');
  form.reset();
  element('dialog-title').textContent = application ? 'Change application' : 'Add application';
  element('form-error').textContent = '';

  if (application) {
    for (const name of ['company', 'position', 'city', 'link', 'status', 'notes']) {
      form.elements[name].value = application[name];
    }
  }

  // The server only accepts http and https here, so the link cannot run code.
  const link = application?.link ?? '';
  element('open-link').hidden = link === '';
  element('open-link').href = link;
  element('open-link').textContent = `Open ${link}`;

  element('history-section').hidden = !application;
  element('history').replaceChildren(...(history ?? []).map(({ day, status }) => {
    const item = create('li');
    item.append(create('span', day, 'secondary'), create('span', LABELS[status]));
    return item;
  }));

  element('created').textContent = `Added to this list on ${application?.created}.`;

  element('delete').hidden = !application;
  showConfirmation(false);
  showDayField();
  element('dialog').showModal();
}

/** The day belongs to a status change, so it is only asked for when the status is new. */
function showDayField() {
  const isNew = element('status').value !== opened?.status;
  element('day-field').hidden = !isNew;
  if (!isNew) element('day').value = '';
}

function showConfirmation(visible) {
  element('confirm').hidden = !visible;
  element('buttons').hidden = visible;
}

/** Runs a change. The dialog stays open with everything typed in it if the change fails. */
async function change(action) {
  if (busy) return;
  busy = true;
  try {
    const result = await action();
    element('dialog').close();
    await loadBoard();
    // The board was built again, so the keyboard focus has to be set again as well.
    const card = result && element(`application-${result.application.id}`);
    (card ?? element('add')).focus();
  } catch (error) {
    showConfirmation(false);
    element('form-error').textContent = error.message;
  } finally {
    busy = false;
  }
}

function save(event) {
  event.preventDefault();
  const input = Object.fromEntries(new FormData(element('form')));
  // An empty date field gives an empty text, but the API expects a day or null.
  input.day = input.day || null;
  change(() => (opened
    ? request('PUT', `/api/applications/${opened.id}`, input)
    : request('POST', '/api/applications', input)));
}

element('status').append(...Object.entries(LABELS).map(([status, label]) => new Option(label, status)));
element('status').addEventListener('change', showDayField);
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
element('confirm-delete').addEventListener('click', () =>
  change(() => request('DELETE', `/api/applications/${opened.id}`)));

loadBoard();
