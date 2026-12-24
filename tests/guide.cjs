// Optional browser checks. Set RR_CHROME to a local Chromium executable and
// provide playwright-core. All contexts are isolated, offline and short-lived.
'use strict'
const { chromium } = require('playwright-core')
const fs = require('node:fs')
const path = require('node:path')
const { pathToFileURL } = require('node:url')
const assert = require('node:assert/strict')
const root = path.resolve(__dirname, '..')
const guide = path.join(root, 'RomRedux-Guide.html')
const publicFile = path.join(root, 'web/index.html')
const output = process.argv[2]
const codes = ['tr','en','de','es','fr','it','pl','pt']
const release = 'https://github.com/hero-999-dev/RomRedux/releases/latest'
async function main(){
  assert.deepEqual(fs.readFileSync(publicFile),fs.readFileSync(guide))
  if (output) fs.mkdirSync(output)
  const browser = await chromium.launch({executablePath:process.env.RR_CHROME,chromiumSandbox:true,headless:true,
    args:['--disable-background-networking','--disable-sync','--disable-component-update','--disable-default-apps','--disable-extensions','--no-default-browser-check','--disable-gpu']})
  try {
    let count = 0, actions = 0
    const errors = []
    for(const mode of ['light','dark']){
      const ctx = await browser.newContext({colorScheme:mode,offline:true})
      await ctx.route(/^https?:/,route=>{errors.push('external request');return route.abort()})
      const page = await ctx.newPage()
      page.on('pageerror',error=>errors.push(error.message))
      page.on('console',msg=>{if(msg.type()==='error')errors.push(msg.text())})
      for(const doc of [guide,publicFile]){
        await page.goto(pathToFileURL(doc).href)
        for(const code of codes){
          await page.locator('#lang').selectOption(code)
          const translation=code==='tr'?{}:JSON.parse(fs.readFileSync(path.join(root,'lang',code+'.json'),'utf8'))
          const advice=await page.locator('[data-k="whyIdle"]').innerText()
          for(const key of ['Ayarlar','Boştayken öner','İncele','Yeniden sıkıştır','Ertele']){
            assert.ok(advice.includes(translation[key] || key),code+' idle option '+key)
          }
          assert.ok(advice.includes('30') && advice.includes('6'),code+' idle timing')
          const weekly=await page.locator('[data-k="a6"]').textContent()
          const methods=await page.locator('[data-k="a7"]').textContent()
          for(const key of ['Sıkıştır','Korunanlar']){
            assert.ok(weekly.includes(translation[key] || key),code+' repeat safeguards '+key)
          }
          for(const key of ['40','LZX',translation['Ölç'] || 'Ölç']){
            assert.ok(methods.includes(key),code+' method estimates '+key)
          }
          const status = await page.evaluate(()=>{
            const missing = [...document.querySelectorAll('[data-k]')].filter(e=>!e.textContent.trim()).length
            const bad = [...document.links].filter(a=>a.hash && !document.getElementById(a.hash.slice(1))).length
            const downloads = [...document.links].filter(a=>!a.hash).map(a=>a.href)
            return {missing,bad,lang:document.documentElement.lang,downloads,images:[...document.images].every(i=>i.naturalWidth>0)}
          })
          assert.deepEqual(status,{missing:0,bad:0,lang:code,downloads:[release,release],images:true})
          for(const [width,height] of [[320,740],[390,844],[768,1024],[1024,768],[1440,940]]){
            await page.setViewportSize({width,height})
            const result=await page.evaluate(()=>{
              const w=document.documentElement.clientWidth
              return {overflow:document.documentElement.scrollWidth-w,
                bad:[...document.querySelectorAll('button, a, select, h1, h2, .number, .row, output, .pkg')].filter(el=>{
                  const b=el.getBoundingClientRect()
                  return b.left<-.51 || b.right>w+.51 || el.scrollWidth-el.clientWidth>1 && el.clientWidth>0
                }).map(el=>el.tagName+'#'+el.id+' '+el.className)}
            })
            assert.deepEqual(result,{overflow:0,bad:[]},JSON.stringify({code,mode,width,result}))
            if(output && doc===guide && code==='tr' && [1440,390].includes(width)){
              await page.screenshot({path:path.join(output,mode+'-'+width+'.png'),fullPage:true})
            }
            count++
          }
          await page.setViewportSize({width:360,height:800})
          const checks=await page.evaluate(()=>{
            const one=id=>document.getElementById(id)
            const options=[...document.querySelectorAll('.demo input')]
            const states=[]
            for (const mask of [0,1,2,4,7,3]){
              options.forEach((box,i)=>{if(box.checked!==Boolean(mask & (1<<i)))box.click()})
              states.push([one('size').textContent,one('saved').textContent])
            }
            const tests=[]
            for (const button of one('scenarios').querySelectorAll('button')){
              button.click()
              tests.push([one('delta').textContent.replace(/\D/g,''),one('simnote').textContent.length>20])
            }
            const packages=[]
            for (const button of one('systems').querySelectorAll('button')){
              button.click()
              packages.push([one('packages').childElementCount,one('transition').hidden,document.documentElement.scrollWidth<=360])
            }
            one('scenarios').firstElementChild.click()
            one('systems').firstElementChild.click()
            const questions=[...document.querySelectorAll('details')]
            questions.forEach(q=>q.querySelector('summary').click())
            const open=questions.filter(q=>q.open && q.querySelector('p').textContent.trim()).length
            questions.forEach(q=>q.querySelector('summary').click())
            return {states,tests,packages,open}
          })
          assert.deepEqual(checks.states.map(s=>s[0]),[0,28,12,8,48,40].map(n=>n+' GiB'))
          assert.deepEqual(checks.states.map(s=>s[1]),['0 GiB','≈ 9 GiB','≈ 3 GiB','≈ 0 GiB','≈ 12 GiB','≈ 12 GiB'])
          assert.deepEqual(checks.tests,[['0',true],['1024',true],['4076',true]])
          assert.deepEqual(checks.packages,[[1,true,true],[2,false,true],[2,true,true]])
          assert.equal(checks.open,8)
          actions++
        }
      }
      await ctx.close()
    }
    const ctx = await browser.newContext({javaScriptEnabled:false,offline:true})
    const page = await ctx.newPage()
    await page.goto(pathToFileURL(guide).href)
    assert.ok((await page.locator('body').innerText()).includes('RomRedux.app'))
    assert.equal(await page.locator('details').count(),8)
    assert.ok((await page.locator('[data-k="a6"]').textContent()).includes('Korunanlar'))
    assert.ok((await page.locator('[data-k="a7"]').textContent()).includes('LZX'))
    await ctx.close()
    assert.deepEqual(errors,[])
    console.log(JSON.stringify({layouts:count,interactions:actions,languages:codes.length,offline:true,noScript:true,errors}))
  } finally {await browser.close()}
}
main().catch(e=>{console.error(e);process.exitCode=1})
