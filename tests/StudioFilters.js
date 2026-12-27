'use strict';
// Run with node tests/StudioFilters.js. Only the workspace controls need DOM stubs.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const filename = path.join(__dirname, '../src/studio-web/sunpanel.js');
let repaint;
class MutationObserver {
  constructor(callback) { this.callback = callback; }
  observe(target, options) {
    assert.equal(target, table);
    assert.ok(options.childList && options.subtree);
    repaint = this.callback;
  }
}
const ctx = vm.createContext({MutationObserver,window:{}});
const bridge = path.join(path.dirname(filename),'dock.js');
vm.runInContext(fs.readFileSync(bridge,'utf8'),ctx,{filename:bridge});
vm.runInContext(fs.readFileSync(filename, 'utf8'), ctx, {filename});

const checked = new Set([2, 8]);
const rows = new Map();
function add(id, draft, aliases) {
  const row = {hidden:false, style:{}};
  const check = {
    checked:checked.has(id),
    closest:selector=>selector === '.sun-row' ? row : null,
    matches:selector=>selector === '.sun-identity > input[type=checkbox]'
  };
  const title = 'App ' + id;
  rows.set(id, {item:{id, title, aliases}, title:{textContent:title}, draft, check, row,
    busy:()=>id===3});
}
add(10, {choice:null}, ['Inbox', 'Mail Service']);
add(2, {}, ['Mail Client']);
add(7, {file:'sheet'}, ['Mail App']);
add(4, {choice:0});
add(8, {theme:'silver'}, ['Mail Tool']);
add(3, {picked:'upload'});
add(6, {file:'sheet', choice:-1, theme:'saved'});
add(1, {file:null, choice:null});

const listeners = new Map();
const table = {
  addEventListener(type, fn) {
    if (!listeners.has(type)) listeners.set(type, []);
    listeners.get(type).push(fn);
  },
  dispatchEvent(event) {
    for (const fn of listeners.get(event.type)) fn(event);
  }
};
const all = {}, selection = {}, reset = {}, empty = {};
const order = {value:'default'}, filter = {value:'all'}, search = {value:''}, label = {lastChild:{}};
let designed=new Set(rows.keys());
ctx.bindIconFilters({table, rows, checked, all, label, selection, reset, order, filter, search, empty,
  undesigned:r=>!designed.has(r.item.id)});

function visible() {
  return [...rows.values()].filter(r=>!r.row.hidden)
    .sort((a,b)=>a.row.style.order-b.row.style.order).map(r=>r.item.id);
}
function sortBy(value) {
  const before = [filter.value, search.value];
  order.value = value;
  order.onchange();
  assert.deepEqual([filter.value, search.value], before);
  return visible();
}
function filterBy(value) {
  const before = [order.value, search.value];
  filter.value = value;
  filter.onchange();
  assert.deepEqual([order.value, search.value], before);
  return visible();
}
function find(value) { search.value = value; search.oninput(); return visible(); }
function selectAll(value) { all.checked = value; all.onchange(); }
function candidates(id, file) {
  const r = rows.get(id);
  r.draft.file = file;
  const picks = {closest:r.check.closest, classList:{contains:name=>name==='sun-picks'}};
  repaint([{type:'childList', target:picks}]);
}
function selected(ids) {
  assert.deepEqual(new Set(checked), new Set(ids));
  for (const [id,r] of rows) assert.equal(r.check.checked, ids.includes(id), 'checkbox ' + id);
}

const original = [10,2,7,4,8,3,6,1];
assert.deepEqual(visible(), original);
assert.equal(all.indeterminate, true);
assert.deepEqual(sortBy('name'), [1,2,3,4,6,7,8,10]);
assert.deepEqual(sortBy('reverse'), [10,8,7,6,4,3,2,1]);
assert.deepEqual(sortBy('checked'), [2,8,10,7,4,3,6,1]);
assert.deepEqual(sortBy('unchecked'), [10,7,4,3,6,1,2,8]);
assert.deepEqual(sortBy('picked'), [4,6,10,2,7,8,3,1]);
assert.deepEqual(sortBy('status'), [3,10,2,8,1,7,4,6]);
assert.deepEqual(sortBy('default'), original);

// Coverage is a property of the saved theme, not the active reference.
function changeTheme(ids) {
  designed=new Set([...rows.keys()].filter(id=>!ids.includes(id)));
  table.dispatchEvent({type:'designchange'});
  return visible();
}
assert.deepEqual(filterBy('undesigned'), []);
assert.match(empty.textContent,/未设计/);
assert.deepEqual(changeTheme([7,2,3]), [2,7,3]);
assert.deepEqual(sortBy('name'), [2,3,7]);
assert.deepEqual(find('mail'), [2,7]);
assert.deepEqual(changeTheme([10,2,1]), [2,10]);
assert.equal(order.value,'name');
assert.equal(search.value,'mail');
selectAll(true);
selected([2,8,10]);
assert.deepEqual(changeTheme([]), []);
assert.equal(all.disabled,true);
selected([2,8,10]);
assert.deepEqual(changeTheme([10]), [10]);
selectAll(false);
selected([2,8]);
find(''); sortBy('default');

assert.deepEqual(filterBy('missing'), [10,2,1]);
assert.deepEqual(sortBy('name'), [1,2,10]);
assert.deepEqual(sortBy('reverse'), [10,2,1]);
assert.deepEqual(filterBy('unpicked'), [7]);
assert.deepEqual(filterBy('unmarked'), [10,7,6,4,3,1]);
assert.deepEqual(filterBy('pending'), [10,1]);
assert.deepEqual(find('  mAiL  '), [10]);
assert.deepEqual(filterBy('missing'), [10,2]);
assert.deepEqual(sortBy('name'), [2,10]);
selected([2,8]);
assert.match(selection.textContent, /筛选外 1 项/);
assert.equal(all.indeterminate, true);
selectAll(true);
selected([2,8,10]);
assert.equal(all.checked, true);
selectAll(false);
selected([8]);
assert.deepEqual(filterBy('all'), [2,7,8,10]);
assert.deepEqual(find('App 7'), [7]);
assert.deepEqual(find(''), [1,2,3,4,6,7,8,10]);
assert.deepEqual(sortBy('default'), original);
selected([8]);

// An individual checkbox updates the selection set before its change bubbles.
assert.deepEqual(filterBy('pending'), [10,2,1]);
const check = rows.get(2).check;
check.checked = true;
checked.add(2);
table.dispatchEvent({type:'change', target:check});
assert.deepEqual(visible(), [10,1]);
rows.get(1).draft.file = 'new sheet';
table.dispatchEvent({type:'promptchange'});
assert.deepEqual(visible(), [10]);
selectAll(true);
assert.deepEqual(visible(), []);
assert.equal(all.disabled, true);
assert.equal(empty.hidden, false);
assert.deepEqual(filterBy('all'), original);
assert.equal(empty.hidden, true);
assert.equal(all.indeterminate, true);
selected([2,8,10]);
assert.deepEqual(filterBy('unpicked'), [7,1]);
candidates(2, 'new candidates');
assert.deepEqual(visible(), [2,7,1]);
candidates(2, null);
assert.deepEqual(visible(), [7,1]);
assert.deepEqual(filterBy('pending'), []);
reset.onclick();
selected([]);
assert.equal(reset.hidden, true);
assert.deepEqual(visible(), [10,2]);
candidates(10, 'new candidates');
assert.deepEqual(visible(), [2]);
candidates(10, null);
assert.deepEqual(visible(), [10,2]);
console.log('PASS Studio independent icon sorting, combined filters and visible-only selection');

// A tray action can sort on the other side of its owner alphabetically.
// Keep only unambiguous, non-status actions in the same visual group.
rows.clear();
designed.clear();
for(const [id,kind,ownerId,status] of [
  [2,'hidden',8,false],[4,'tray',8,true],[7,'tray',null,false],
  [8,'app',null,false],[10,'tray',8,false]
]){
  add(id,{choice:null});
  Object.assign(rows.get(id).item,{kind,ownerId,status});
}
filterBy('all');
assert.deepEqual(sortBy('default'),[4,7,8,2,10]);
assert.deepEqual(sortBy('name'),[4,7,8,2,10]);
assert.deepEqual(sortBy('reverse'),[8,10,2,7,4]);
assert.deepEqual(find('App 8'),[8,10,2]);
find('');
function checkOwner(value){
  const target=rows.get(8).check;
  target.checked=value;
  if(value)checked.add(8);else checked.delete(8);
  table.dispatchEvent({type:'change',target});
}
checkOwner(true);
selected([2,8,10]);
checkOwner(false);
selected([]);
rows.get(10).draft.choice=-2;
checkOwner(true);
selected([2,8]);
assert.deepEqual(filterBy('tray-pending'),[2,7,4]);
rows.get(2).draft.choice=-2;
candidates(2,null);
assert.deepEqual(visible(),[7,4]);
assert.deepEqual(filterBy('undesigned'),[8,10,2,7,4]);
assert.deepEqual(changeTheme([2,4,10]),[10,2,4]);
console.log('PASS Studio app and tray grouping, manual overrides and pending tray filter');
