// Cinedex — affichage web. Tout le texte venu du catalogue passe par textContent : jamais de HTML construit
// à partir des données (un synopsis qui contiendrait une balise reste du texte).
(function () {
  'use strict';

  var L = {};
  var state = { view: 'home', home: null, heroTimer: 0, lastFocus: null, overlayDepth: 0 };
  var reduced = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  var $ = function (id) { return document.getElementById(id); };
  var main = $('main'), overlay = $('overlay'), sheet = $('sheet'), player = $('player'), frame = $('playerFrame');

  function el(tag, cls, text) {
    var e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  }

  function button(cls, text, onClick) {
    var b = el('button', cls, text);
    b.type = 'button';
    if (onClick) b.addEventListener('click', onClick);
    return b;
  }

  function fmt(text, value) { return String(text).replace('{0}', value); }

  function api(path) {
    return fetch(path, { credentials: 'same-origin', cache: 'no-store' }).then(function (r) {
      if (r.status === 401) { location.href = '/login'; throw new Error('auth'); }
      if (!r.ok) throw new Error(String(r.status));
      return r.json();
    }, function (e) { toast(L.offline || 'Cinedex ?'); throw e; });
  }

  var toastTimer = 0;
  function toast(text) {
    var t = $('toast');
    t.textContent = text;
    t.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { t.hidden = true; }, 6000);
  }

  function rating(value) { return value == null ? null : (Math.round(value * 10) / 10).toFixed(1); }

  // ---------- Vignettes ----------
  function card(item) {
    var b = button('card' + (item.isCollection ? ' collection' : ''));
    var label = item.title + (item.year ? ' (' + item.year + ')' : '');
    b.setAttribute('aria-label', label);
    var ph = function () { b.appendChild(el('span', 'ph', item.title)); };
    if (item.hasPoster) {
      var img = el('img');
      img.alt = '';
      img.loading = 'lazy';
      img.decoding = 'async';
      img.src = item.isCollection ? '/img/c/' + item.id : '/img/t/' + item.id + '/poster';
      img.addEventListener('error', function () { img.remove(); ph(); });
      b.appendChild(img);
    } else {
      ph();
    }
    if (item.isSeries) b.appendChild(el('span', 'badge', L.series1));
    var cap = el('span', 'cap');
    cap.appendChild(el('b', null, item.title));
    var bits = [];
    if (item.year) bits.push(String(item.year));
    var line = el('span', null, bits.join(' · '));
    cap.appendChild(line);
    if (item.rating != null) {
      if (bits.length) line.appendChild(document.createTextNode(' · '));
      line.appendChild(el('span', 'rating', '★ ' + rating(item.rating)));
    }
    b.appendChild(cap);
    b.addEventListener('click', function () {
      if (item.isCollection) openCollection(item.id); else openTitle(item.id);
    });
    return b;
  }

  // ---------- Accueil ----------
  function renderHome(home) {
    main.textContent = '';
    stopHeroVideo();
    if (home.hero) main.appendChild(hero(home.hero));
    var rows = el('div', 'rows' + (home.hero ? '' : ' flat'));
    if (!home.rows.length) {
      main.appendChild(el('p', 'empty', L.empty));
      return;
    }
    home.rows.forEach(function (r) { rows.appendChild(row(r)); });
    main.appendChild(rows);
  }

  function hero(h) {
    var s = el('section', 'hero');
    s.setAttribute('aria-label', h.title);
    if (h.hasBackdrop || h.hasPoster) {
      var art = el('div', 'hero-art' + (h.hasBackdrop ? '' : ' poster'));
      var img = el('img');
      img.alt = '';
      img.src = '/img/t/' + h.id + '/' + (h.hasBackdrop ? 'backdrop' : 'poster');
      art.appendChild(img);
      s.appendChild(art);
    }
    var video = el('div', 'hero-video');
    s.appendChild(video);
    var text = el('div', 'hero-text');
    text.appendChild(el('h1', null, h.title));
    if (h.meta) text.appendChild(el('p', 'meta', h.meta));
    if (h.overview) text.appendChild(el('p', 'overview', h.overview));
    var actions = el('div', 'actions');
    if (h.trailer) actions.appendChild(button('btn primary', '▶  ' + L.trailer, function () { playTrailer(h.trailer); }));
    actions.appendChild(button('btn ghost', 'ⓘ  ' + L.info, function () { openTitle(h.id); }));
    text.appendChild(actions);
    s.appendChild(text);
    if (h.trailer && !reduced && window.innerWidth >= 900) {
      var sound = button('sound', '🔇');
      sound.hidden = true;
      sound.setAttribute('aria-label', L.sound);
      s.appendChild(sound);
      // Aperçu muet après quelques secondes, comme une affiche qui s'anime. Le son se met à la demande.
      state.heroTimer = setTimeout(function () { startHeroVideo(video, sound, h.trailer); }, 4000);
    }
    return s;
  }

  function youTube(id, extra) {
    return 'https://www.youtube-nocookie.com/embed/' + encodeURIComponent(id) + '?' + extra + '&playsinline=1&rel=0&modestbranding=1';
  }

  function iframe(src, title) {
    var f = document.createElement('iframe');
    f.src = src;
    f.title = title;
    f.allow = 'autoplay; encrypted-media; picture-in-picture; fullscreen';
    f.allowFullscreen = true;
    // Le lecteur YouTube refuse de s'ouvrir sans origine : on n'envoie que l'origine, jamais l'adresse complète.
    f.referrerPolicy = 'strict-origin';
    return f;
  }

  function startHeroVideo(box, sound, id) {
    if (state.view !== 'home' || !overlay.hidden) return;
    var f = iframe(youTube(id, 'autoplay=1&mute=1&controls=0&loop=1&playlist=' + encodeURIComponent(id) + '&enablejsapi=1&disablekb=1&iv_load_policy=3'), L.trailer);
    f.tabIndex = -1;
    f.addEventListener('load', function () { setTimeout(function () { box.classList.add('on'); sound.hidden = false; }, 1200); });
    box.appendChild(f);
    var muted = true;
    sound.onclick = function () {
      muted = !muted;
      f.contentWindow.postMessage(JSON.stringify({ event: 'command', func: muted ? 'mute' : 'unMute', args: [] }), 'https://www.youtube-nocookie.com');
      sound.textContent = muted ? '🔇' : '🔊';
      sound.setAttribute('aria-label', muted ? L.sound : L.mute);
    };
  }

  function stopHeroVideo() {
    clearTimeout(state.heroTimer);
    var v = document.querySelector('.hero-video');
    if (v) { v.textContent = ''; v.classList.remove('on'); }
    var s = document.querySelector('.sound');
    if (s) s.hidden = true;
  }

  function row(r) {
    var s = el('section', 'row');
    var head = el('div', 'row-head');
    var h = el('h2', null, r.title);
    head.appendChild(h);
    if (r.total > r.items.length) {
      head.appendChild(button('all', L.seeAll + ' (' + r.total + ')', function () { go('row', r.key); }));
    }
    s.appendChild(head);
    var track = el('div', 'track');
    r.items.forEach(function (item) { track.appendChild(card(item)); });
    var rtl = document.dir === 'rtl';
    var prev = button('arrow prev', rtl ? '›' : '‹', function () { scrollTrack(track, -1); });
    var next = button('arrow next', rtl ? '‹' : '›', function () { scrollTrack(track, 1); });
    prev.setAttribute('aria-label', L.previous);
    next.setAttribute('aria-label', L.next);
    prev.tabIndex = -1;
    next.tabIndex = -1;
    s.appendChild(prev);
    s.appendChild(track);
    s.appendChild(next);
    // Flèches masquées en bout de rangée (scrollLeft est négatif en écriture de droite à gauche).
    var arrows = function () {
      var x = Math.abs(track.scrollLeft), end = track.scrollWidth - track.clientWidth - 2;
      prev.disabled = x <= 2;
      next.disabled = x >= end;
    };
    track.addEventListener('scroll', arrows, { passive: true });
    requestAnimationFrame(arrows);
    return s;
  }

  function scrollTrack(track, direction) {
    var sign = document.dir === 'rtl' ? -1 : 1;
    track.scrollBy({ left: sign * direction * track.clientWidth * 0.85, behavior: reduced ? 'auto' : 'smooth' });
  }

  // ---------- Grilles ----------
  function renderGrid(title, items, total) {
    stopHeroVideo();
    main.textContent = '';
    var wrap = el('div', 'rows flat');
    var head = el('div', 'page-head');
    head.appendChild(el('h1', null, title));
    head.appendChild(el('span', 'count', fmt(L.count, total == null ? items.length : total)));
    wrap.appendChild(head);
    if (!items.length) {
      wrap.appendChild(el('p', 'empty', L.noResult));
      main.appendChild(wrap);
      return;
    }
    var grid = el('div', 'grid');
    wrap.appendChild(grid);
    main.appendChild(wrap);
    // Par paquets : un catalogue de 10 000 titres ne fige pas la page.
    var i = 0;
    function more() {
      var stop = Math.min(items.length, i + 120);
      for (; i < stop; i++) grid.appendChild(card(items[i]));
      if (i < items.length) {
        var sentinel = el('div');
        grid.appendChild(sentinel);
        var io = new IntersectionObserver(function (entries) {
          if (entries[0].isIntersecting) { io.disconnect(); sentinel.remove(); more(); }
        }, { rootMargin: '800px' });
        io.observe(sentinel);
      }
    }
    more();
  }

  // ---------- Navigation ----------
  function setCurrent(view) {
    Array.prototype.forEach.call(document.querySelectorAll('#nav button'), function (b) {
      if (b.getAttribute('data-view') === view) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
    });
  }

  function go(view, arg) {
    var hash = view === 'home' ? '#' : '#' + view + (arg != null ? '/' + encodeURIComponent(arg) : '');
    if (location.hash !== hash && !(hash === '#' && location.hash === '')) location.hash = hash; else route();
  }

  function route() {
    closeOverlay(true);
    var parts = location.hash.replace(/^#/, '').split('/');
    var view = parts[0] || 'home', arg = parts.length > 1 ? decodeURIComponent(parts.slice(1).join('/')) : null;
    state.view = view;
    setCurrent(view === 'row' ? '' : view);
    window.scrollTo(0, 0);
    if (view === 'movies' || view === 'series') {
      api('/api/row/' + view).then(function (r) { renderGrid(r.title, r.items, r.total); }, function () {});
    } else if (view === 'row' && arg) {
      api('/api/row/' + encodeURIComponent(arg)).then(function (r) { renderGrid(r.title, r.items, r.total); }, function () { go('home'); });
    } else if (view === 'search' && arg) {
      $('q').value = arg;
      api('/api/search?q=' + encodeURIComponent(arg)).then(function (items) { renderGrid('« ' + arg + ' »', items); }, function () {});
    } else {
      state.view = 'home';
      setCurrent('home');
      api('/api/home').then(function (data) { state.home = data.home; renderHome(data.home); }, function () {});
    }
  }

  // ---------- Fiche ----------
  function openOverlay(build) {
    stopHeroVideo();
    if (overlay.hidden) {
      state.lastFocus = document.activeElement;
      history.pushState({ overlay: true }, '');
      state.overlayDepth = 1;
    }
    sheet.textContent = '';
    build(sheet);
    var close = button('close', '✕', function () { history.back(); });
    close.setAttribute('aria-label', L.close);
    sheet.insertBefore(close, sheet.firstChild);
    overlay.hidden = false;
    overlay.scrollTop = 0;
    document.body.classList.add('locked');
    close.focus();
  }

  function closeOverlay(silent) {
    if (overlay.hidden) return;
    overlay.hidden = true;
    sheet.textContent = '';
    document.body.classList.remove('locked');
    state.overlayDepth = 0;
    if (!silent && state.lastFocus && document.contains(state.lastFocus)) state.lastFocus.focus();
  }

  function art(container, item, title) {
    var a = el('div', 'sheet-art' + (item.hasBackdrop ? '' : ' poster'));
    if (item.hasBackdrop || item.hasPoster) {
      var img = el('img');
      img.alt = '';
      img.src = '/img/t/' + item.id + '/' + (item.hasBackdrop ? 'backdrop' : 'poster');
      a.appendChild(img);
    }
    var t = el('div', 'sheet-title');
    var h = el('h2', null, title);
    h.id = 'sheetTitle';
    t.appendChild(h);
    a.appendChild(t);
    container.appendChild(a);
    return t;
  }

  function openTitle(id) {
    api('/api/title/' + encodeURIComponent(id)).then(function (d) {
      openOverlay(function (s) {
        var head = art(s, d, d.title);
        var actions = el('div', 'actions');
        if (d.trailer) actions.appendChild(button('btn primary', '▶  ' + L.trailer, function () { playTrailer(d.trailer); }));
        if (actions.childNodes.length) head.appendChild(actions);

        var body = el('div', 'sheet-body');
        var left = el('div');
        var facts = el('p', 'facts');
        [d.year, d.runtime].forEach(function (v) { if (v) facts.appendChild(el('span', null, String(v))); });
        if (d.certification) facts.appendChild(el('span', 'cert', d.certification));
        if (d.isSeries) facts.appendChild(el('span', 'cert', L.series1));
        if (facts.childNodes.length) left.appendChild(facts);
        var chips = el('div', 'chips');
        var r = d.ratings || {};
        if (r.imdb != null) { var c = el('span', 'chip imdb'); c.appendChild(el('b', null, 'IMDb ')); c.appendChild(document.createTextNode(rating(r.imdb))); chips.appendChild(c); }
        if (r.tmdb != null) chips.appendChild(el('span', 'chip', 'TMDb ' + rating(r.tmdb)));
        if (r.metascore != null) chips.appendChild(el('span', 'chip', 'Metacritic ' + r.metascore));
        if (r.tomatometer != null) chips.appendChild(el('span', 'chip', 'Rotten Tomatoes ' + r.tomatometer + ' %'));
        if (chips.childNodes.length) left.appendChild(chips);
        if (d.tagline) left.appendChild(el('p', 'tagline', d.tagline));
        if (d.overview) left.appendChild(el('p', null, d.overview));
        if (d.originalTitle) left.appendChild(el('p', 'tagline', d.originalTitle));
        body.appendChild(left);

        var side = el('div', 'side');
        function line(label, text) {
          if (!text) return;
          var p = el('p');
          p.appendChild(el('b', null, label + ' : '));
          p.appendChild(document.createTextNode(text));
          side.appendChild(p);
        }
        line(L.directors, d.directors.join(', '));
        line(L.cast, d.cast.map(function (c) { return c.name; }).join(', '));
        if (d.genres.length) side.appendChild(el('p', null, d.genres.join(', ')));
        if (d.collection) {
          var p = el('p');
          p.appendChild(el('b', null, L.collection + ' : '));
          p.appendChild(button('linkish', d.collection.name, function () { openCollection(d.collection.id, true); }));
          side.appendChild(p);
        }
        body.appendChild(side);
        s.appendChild(body);

        if (d.similar.length) s.appendChild(section(L.similar, d.similar));
      });
    }, function () {});
  }

  function openCollection(id, replace) {
    api('/api/collection/' + encodeURIComponent(id)).then(function (c) {
      var show = function (s) {
        var a = el('div', 'sheet-art poster');
        var t = el('div', 'sheet-title');
        var h = el('h2', null, c.name);
        h.id = 'sheetTitle';
        t.appendChild(h);
        t.appendChild(el('p', 'facts', fmt(L.count, c.items.length)));
        a.appendChild(t);
        s.appendChild(a);
        s.appendChild(section(null, c.items));
      };
      openOverlay(show);
    }, function () {});
  }

  function section(title, items) {
    var s = el('div', 'sheet-section');
    if (title) s.appendChild(el('h3', null, title));
    var grid = el('div', 'grid');
    items.forEach(function (item) { grid.appendChild(card(item)); });
    s.appendChild(grid);
    return s;
  }

  // ---------- Bande-annonce ----------
  function playTrailer(id) {
    stopHeroVideo();
    state.lastPlayerFocus = document.activeElement;
    frame.textContent = '';
    frame.appendChild(iframe(youTube(id, 'autoplay=1'), L.trailer));
    player.hidden = false;
    history.pushState({ player: true }, '');
    $('playerClose').focus();
  }

  function closePlayer() {
    if (player.hidden) return false;
    player.hidden = true;
    frame.textContent = '';
    if (state.lastPlayerFocus && document.contains(state.lastPlayerFocus)) state.lastPlayerFocus.focus();
    return true;
  }

  $('playerClose').addEventListener('click', function () { history.back(); });
  $('playerClose').setAttribute('aria-label', 'Fermer');

  window.addEventListener('popstate', function () {
    if (closePlayer()) return;
    if (!overlay.hidden) { closeOverlay(false); return; }
  });
  window.addEventListener('hashchange', route);
  overlay.addEventListener('click', function (e) { if (e.target === overlay) history.back(); });

  // ---------- Télécommande et clavier : déplacement « spatial » entre les vignettes ----------
  var directions = { ArrowLeft: 'left', ArrowRight: 'right', ArrowUp: 'up', ArrowDown: 'down' };

  function focusables() {
    var scope = !player.hidden ? player : (!overlay.hidden ? sheet : document.body);
    return Array.prototype.filter.call(scope.querySelectorAll('button, input, a[href]'), function (e) {
      return !e.disabled && e.tabIndex >= 0 && e.offsetParent !== null && !e.classList.contains('skip');
    });
  }

  function move(dir) {
    var items = focusables(), cur = document.activeElement;
    if (!cur || items.indexOf(cur) < 0) {
      var first = items.filter(function (e) { return e.classList.contains('card'); })[0] || items[0];
      if (first) first.focus();
      return;
    }
    var r = cur.getBoundingClientRect(), cx = r.left + r.width / 2, cy = r.top + r.height / 2;
    var best = null, bestScore = Infinity, horizontal = dir === 'left' || dir === 'right';
    items.forEach(function (e) {
      if (e === cur) return;
      var b = e.getBoundingClientRect(), dx = b.left + b.width / 2 - cx, dy = b.top + b.height / 2 - cy;
      var ok = dir === 'left' ? dx < -4 : dir === 'right' ? dx > 4 : dir === 'up' ? dy < -4 : dy > 4;
      if (!ok) return;
      if (horizontal && Math.abs(dy) > r.height / 2) return; // gauche/droite : rester dans la rangée
      var score = horizontal ? Math.abs(dx) + Math.abs(dy) * 3 : Math.abs(dy) + Math.abs(dx) * 0.6;
      if (score < bestScore) { bestScore = score; best = e; }
    });
    if (best) {
      best.focus({ preventScroll: true });
      best.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: reduced ? 'auto' : 'smooth' });
      if (!horizontal) {
        var rect = best.getBoundingClientRect();
        if (rect.top < 80) window.scrollBy(0, rect.top - 100);
      }
    }
  }

  document.addEventListener('keydown', function (e) {
    var t = e.target;
    var typing = t && t.tagName === 'INPUT';
    if (e.key === 'Escape' || e.key === 'BrowserBack' || e.key === 'GoBack' || e.keyCode === 461 || e.keyCode === 10009) {
      if (!player.hidden || !overlay.hidden) { e.preventDefault(); history.back(); return; }
      if (typing) { t.blur(); return; }
    }
    if (typing && (e.key === 'ArrowLeft' || e.key === 'ArrowRight')) return;
    var dir = directions[e.key];
    if (dir && !e.altKey && !e.ctrlKey && !e.metaKey) {
      e.preventDefault();
      move(dir);
    }
  });

  // Barre du haut opaque dès qu'on quitte le bandeau.
  window.addEventListener('scroll', function () { $('top').classList.toggle('solid', window.scrollY > 40); }, { passive: true });

  // ---------- Démarrage ----------
  function applyLabels(data) {
    L = data.labels;
    document.documentElement.lang = data.lang;
    document.documentElement.dir = data.rtl ? 'rtl' : 'ltr';
    document.title = data.home.name + ' · Cinedex';
    $('name').textContent = data.home.name;
    $('q').placeholder = L.search;
    $('q').setAttribute('aria-label', L.searchButton);
    $('skip').textContent = L.home;
    $('playerClose').setAttribute('aria-label', L.close);
    Array.prototype.forEach.call(document.querySelectorAll('#nav button'), function (b) {
      var v = b.getAttribute('data-view');
      b.textContent = L[v];
      b.addEventListener('click', function () { go(v); });
    });
    $('brand').addEventListener('click', function () { go('home'); });
  }

  var searchTimer = 0;
  $('searchForm').addEventListener('submit', function (e) {
    e.preventDefault();
    var q = $('q').value.trim();
    if (q) go('search', q);
  });
  $('q').addEventListener('input', function () {
    clearTimeout(searchTimer);
    var q = $('q').value.trim();
    searchTimer = setTimeout(function () { if (q.length >= 2) go('search', q); else if (!q && state.view === 'search') go('home'); }, 350);
  });

  api('/api/home').then(function (data) {
    applyLabels(data);
    state.home = data.home;
    if (location.hash && location.hash !== '#') route(); else { setCurrent('home'); renderHome(data.home); }
  }, function () {});
})();
