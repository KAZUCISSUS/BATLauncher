'use strict';
const assert=require('node:assert/strict');
let clicks=0;
class Element {
  constructor(href,text){this.href=href;this.innerText=text;}
  getBoundingClientRect(){return {width:1,height:1};}
  click(){clicks++;}
}
global.HTMLElement=Element;
global.getComputedStyle=()=>({visibility:'visible'});
global.location={hostname:'suno.com',pathname:'/create'};
let anchors=[new Element('https://suno.com/@spring','spring')],nav=[new Element('', '50 Credits')];
global.document={querySelectorAll(sel){return sel.includes(' a[href]')?anchors:nav;}};
require('./page.js');
const points=global.BatSunoGenerate.points;
assert.equal(points('spring'),50);
assert.throws(()=>points('summer'),/アカウント/);
nav=[new Element('','0 Credits')];assert.equal(points('spring'),0);
nav=[new Element('','50 credits'),new Element('','20 credits')];assert.throws(()=>points('spring'),/一意/);
nav=[new Element('','Credits unavailable')];assert.throws(()=>points('spring'),/一意/);
anchors=[new Element('https://not-suno.invalid/@spring','spring')];assert.throws(()=>points('spring'),/アカウント/);
assert.equal(clicks,0);
console.log('Suno read-only credit probe: PASS');
