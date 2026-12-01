'use strict';
(() => {
  const script = document.currentScript;
  const manifestURL = new URL(script.dataset.manifest, document.baseURI);
  const siteRoot = new URL('../', manifestURL);
  const cache = new Map();
  const sri = hex => 'sha256-' + btoa(String.fromCharCode(...hex.match(/../g).map(n => parseInt(n, 16))));
  async function checkedFetch(url, integrity) {
    if (!/^sha256-[A-Za-z0-9+/]{43}=$/.test(integrity || '')) throw Error('해시가 없는 리소스: ' + url.pathname.split('/').pop());
    let response;
    try { response = await fetch(url, {integrity, credentials: 'omit'}); }
    catch { throw Error('리소스 검증 실패: ' + url.pathname.split('/').pop()); }
    if (!response.ok) throw Error('리소스 없음: ' + url.pathname.split('/').pop());
    return response;
  }
  window.resourcesReady = (async () => {
    const response = await checkedFetch(manifestURL, script.dataset.manifestIntegrity);
    const manifest = await response.json();
    if (manifest.schema !== 1 || !Array.isArray(manifest.files)) throw Error('리소스 목록 오류');
    const entries = new Map(manifest.files.map(e => [e.path, e]));
    async function resource(relative) {
      const url = new URL(relative, document.baseURI);
      if (url.origin !== siteRoot.origin || !url.pathname.startsWith(siteRoot.pathname)) throw Error('허용되지 않은 리소스');
      const name = 'docs/' + decodeURIComponent(url.pathname.slice(siteRoot.pathname.length));
      const entry = entries.get(name);
      if (!entry || !/^[a-f0-9]{64}$/.test(entry.sha256) || !Number.isSafeInteger(entry.bytes)) throw Error('해시가 없는 리소스: ' + name.split('/').pop());
      if (!cache.has(name)) cache.set(name, (async () => {
        const response = await checkedFetch(url, sri(entry.sha256));
        const bytes = await response.arrayBuffer();
        if (bytes.byteLength !== entry.bytes) throw Error('리소스 크기 불일치: ' + name.split('/').pop());
        return {bytes, type: response.headers.get('content-type')};
      })());
      return cache.get(name);
    }
    const fonts = ['Geist-Regular.ttf', 'Geist-Medium.ttf'].map(async (name, index) => {
      const relative = new URL('assets/fonts/' + name, siteRoot).href;
      const {bytes} = await resource(relative);
      const face = new FontFace('WtpGeist', bytes, {weight: index ? '500 900' : '400', display: 'swap'});
      await face.load();
      document.fonts.add(face);
    });
    async function blob(relative) {
      const item = await resource(relative);
      return item.url ??= URL.createObjectURL(new Blob([item.bytes], {type: item.type}));
    }
    const images = [...document.querySelectorAll('img[data-resource-src]')].map(async image => {
      image.src = await blob(image.dataset.resourceSrc);
    });
    const links = [...document.querySelectorAll('a[data-resource-href]')].map(async link => {
      const image = link.querySelector('[data-resource-src]');
      if (image && new URL(link.dataset.resourceHref, document.baseURI).href !== new URL(image.dataset.resourceSrc, document.baseURI).href) throw Error('이미지 링크 불일치');
      link.href = await blob(link.dataset.resourceHref);
    });
    await Promise.all([...fonts, ...images, ...links]);
    return true;
  })().catch(error => {
    let status = document.getElementById('site-status');
    if (!status) { status = document.createElement('p'); document.querySelector('main').prepend(status); }
    status.className = 'resource-error';
    status.setAttribute('role', 'alert');
    status.textContent = '파일 검증에 실패했습니다. 새로고침해 주세요. ' + error.message;
    return false;
  });
})();