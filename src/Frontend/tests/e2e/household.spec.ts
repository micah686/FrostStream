import { test, expect } from '@playwright/test';
import { mockApi } from './support/api';

const media = 'daaec035-ff84-4784-91cb-87c60c365f7a';
test('view an approved child library in Spanish and request time',async({page})=>{
  let requested=0;
  await mockApi(page,async(route,url)=>{
    if(url.pathname==='/api/household/me'){
      await route.fulfill({json:{language:'es',locked:true,self:{child:true,minutes:30,remaining:90,approved:[media],requested}}});
      return true;
    }
    if(url.pathname==='/api/household'){
      requested=route.request().postDataJSON().minutes;
      await route.fulfill({json:{}});return true;
    }
    return false;
  });
  await page.goto('/library');
  await expect(page.getByRole('heading',{name:'Mis vídeos'})).toBeVisible();
  await expect(page.getByRole('search')).toHaveCount(0);
  await expect(page.locator('img')).toHaveCount(1);
  await page.getByRole('button',{name:'Pedir más tiempo'}).click();
  await expect(page.getByText('15 minutes requested')).toBeVisible();
});

test('share a playlist and revoke the public link',async({page})=>{
  let shared=false;
  const secret='ab'.repeat(32);
  await mockApi(page,async(route,url)=>{
    if(url.pathname==='/api/user/playlists'){
      await route.fulfill({json:[{playlistId:media,name:'Jazz',itemCount:2}]});return true;
    }
    if(url.pathname==='/api/household/manage'){
      const input=route.request().postDataJSON();
      if(input.action==='share')shared=input.playlist===media && !input.download;
      if(input.action==='revoke')shared=false;
      await route.fulfill({json:input.action==='share'?{secret}:{sharing:true,links:shared?[{id:'a',media:[media],expires:1900000000}]:[]}});
      return true;
    }
    return false;
  });
  await page.goto('/household');
  await page.getByRole('combobox',{name:'Share',exact:true}).selectOption(media);
  await page.getByText('Create link',{exact:true}).click();
  await expect(page.getByLabel(/Copy now/)).toHaveValue(new RegExp(secret));
  await page.getByText('Revoke').click();
  await expect(page.getByText('No active links.')).toBeVisible();
});

test('a guest can chat but cannot close the room',async({page})=>{
  let text='';
  await mockApi(page,async(route,url)=>{
    if(url.pathname.endsWith('/captions')){await route.fulfill({json:[]});return true;}
    if(url.pathname==='/api/household'){
      const input=route.request().postDataJSON();
      if(input.action==='chat')text=input.text;
      await route.fulfill({json:{room:{host:false,media,code:'abc',playing:false,position:0,speed:1,people:['Host','Guest'],chat:text?[{name:'Guest',text}]:[]}}});
      return true;
    }
    return false;
  });
  await page.goto('/together?media='+media+'&code=abc');
  await expect(page.getByText('Host, Guest')).toBeVisible();
  await expect(page.getByText('Close room')).toHaveCount(0);
  await page.getByLabel('Room message').fill('hello');
  await page.getByRole('button',{name:'Send'}).click();
  await expect(page.getByRole('log')).toContainText('hello');
});

test('public playlist opens without the signed-in application shell',async({page})=>{
  const secret='de'.repeat(32);
  await page.route('**/api/household/open',async route=>{
    expect(route.request().headers()['x-share']).toBe(secret);
    if(!route.request().headers()['x-password'])await route.fulfill({status:403});
    else await route.fulfill({json:{id:'ab'.repeat(32),label:'Evening mix',count:2,play:false,download:true}});
  });
  await page.goto('/share.html#'+secret);
  await page.getByLabel('Password').fill('example-password');
  await page.getByRole('button',{name:'Open'}).click();
  await expect(page.getByRole('heading',{name:'Evening mix'})).toBeVisible();
  await expect(page.getByRole('link')).toHaveCount(2);
  await expect(page.locator('video')).toBeHidden();
});
