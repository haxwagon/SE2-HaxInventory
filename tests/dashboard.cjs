const fs = require('node:fs'), path = require('node:path'), vm = require('node:vm'), assert = require('node:assert/strict')
class Element {
  constructor(text=''){this.textContent=text;this.children=[];this.events={};this.value=''}
  append(...args){this.children.push(...args)}
  setAttribute(key,value){this[key]=value}
  replaceChildren(){this.children=[]}
  insertRow(){const row=new Element();this.append(row);return row}
  get rows(){return this.children}
  addEventListener(key,fn){this.events[key]=fn}
  click(){this.onclick?.()}
}
const root=path.resolve(__dirname,'..')
for(const demo of [true,false]){
  const page=demo?'preview.html':'native/HaxInventory.Core.Checks/bin/Debug/net9.0/HaxInventory-report.html'
  const html=fs.readFileSync(path.join(root,page),'utf8')
  const elements=Object.fromEntries([...html.matchAll(/\sid="([^"]+)"/g)].map(m=>[m[1],new Element()]))
  elements.snapshot.textContent=html.match(/id="snapshot">([\s\S]*?)<\/script>/)[1]
  const tabs=['Stock','Containers','Transfers','Production'].map(t=>new Element(t))
  const thead=new Element(),tbody=new Element()
  const context=vm.createContext({document:{
    querySelectorAll:()=>tabs,getElementById:id=>elements[id],createElement:()=>new Element(),
    querySelector:key=>({thead,tbody})[key]}})
  vm.runInContext(html.match(/<script>([\s\S]*?)<\/script>/)[1],context)
  assert.equal(elements.bins.textContent,4)
  assert.equal(elements.moves.textContent,2)
  assert.equal(tbody.rows.length,demo?3:2)
  tabs[1].click()
  const tags=tbody.rows[0].children[1].children[0]
  tags.value='[Locked]'; tags.oninput()
  assert.equal(vm.runInContext('config.Containers[data.Stores[0].Id]',context),'[Locked]')
  tabs[2].click();assert.equal(tbody.rows.length,2)
  tabs[3].click()
  assert.equal(elements.automatic.checked,false)
  assert.match(html,/id="automatic" disabled/)
  assert.equal(elements.automatic.onchange,undefined)
  assert(!html.includes("Left Alt"))
  const n=tbody.rows[0].children[2].children[0]
  n.value='500';n.oninput();tbody.rows[0].children[2].events.input()
  assert.equal(vm.runInContext('config.Targets[data.Stock[0].ItemId]',context),500)
  elements.item.value='New part';elements.add.onclick()
  assert.equal(vm.runInContext('config.Targets["New part"]',context),0)
  elements.filter.value='not-an-item';elements.filter.oninput()
  assert.equal(tbody.rows[0].children[0].textContent,'No matching rows')
}
console.log('PASS sample dashboard and generated scan, stock, transfers, filter, rules and target editing')
