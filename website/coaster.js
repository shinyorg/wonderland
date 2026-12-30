// Shiny Wonderland: roller coaster animations.
// Every track is a plain SVG <path>. A lookup table of points along it lets trains
// ride the track, banked to its tangent, either with simple gravity (the hero) or
// driven by scroll position (the strips between sections).
(() => {
  const SVG = 'http://www.w3.org/2000/svg';
  const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  const RIDER_SKIN = ['#FFD9A8', '#F4C08A', '#C98B5A', '#8D5A3B'];
  const RIDER_HAIR = ['#3B1A8F', '#1D1340', '#E2373F', '#F09A00', '#6B3E1F'];

  const el = (name, attrs, parent) => {
    const node = document.createElementNS(SVG, name);
    Object.entries(attrs || {}).forEach(([k, v]) => node.setAttribute(k, v));
    if (parent) parent.appendChild(node);
    return node;
  };

  // Samples the path once, so riding it is an array lookup instead of getPointAtLength per frame.
  function buildTrack(path) {
    const length = path.getTotalLength();
    const count = Math.ceil(length) + 1;
    const xs = new Float32Array(count);
    const ys = new Float32Array(count);
    for (let i = 0; i < count; i++) {
      const p = path.getPointAtLength(Math.min(i, length));
      xs[i] = p.x;
      ys[i] = p.y;
    }
    const at = s => {
      const i = Math.max(0, Math.min(count - 2, Math.floor(s)));
      const a = Math.max(0, i - 3);
      const b = Math.min(count - 1, i + 3);
      return { x: xs[i], y: ys[i], angle: Math.atan2(ys[b] - ys[a], xs[b] - xs[a]) * 180 / Math.PI };
    };
    return { length, count, xs, ys, at };
  }

  // Steel-truss supports from each sampled point down to the ground.
  // A point with more track below it (the top of a loop) gets no support.
  function buildSupports(track, group, ground, spacing) {
    const hasTrackBelow = (x, y) => {
      for (let i = 0; i < track.count; i += 2) {
        if (Math.abs(track.xs[i] - x) < 7 && track.ys[i] > y + 24) return true;
      }
      return false;
    };
    const lines = [];
    let index = 0;
    for (let s = spacing / 2; s < track.length; s += spacing) {
      const { x, y } = track.at(s);
      const height = ground - y;
      const short = height < 42;
      index++;
      // Low track gets a single post every other sample, tall track gets a full truss.
      if (short && height > 6 && index % 2 === 0 && !hasTrackBelow(x, y)) {
        lines.push(`M${x} ${y + 5}V${ground}`);
      }
      const visible = !short && !hasTrackBelow(x, y);
      if (visible) {
        lines.push(`M${x - 4} ${y + 5}V${ground}M${x + 4} ${y + 5}V${ground}`);
        let flip = false;
        for (let yy = y + 12; yy < ground - 8; yy += 16) {
          lines.push(flip ? `M${x + 4} ${yy}L${x - 4} ${yy + 16}` : `M${x - 4} ${yy}L${x + 4} ${yy + 16}`);
          flip = !flip;
        }
      }
    }
    el('path', { d: lines.join(''), class: 'supports' }, group);
  }

  // One coaster car in local coordinates: track at y = 0, riders on top (negative y).
  function buildCar(parent, color, lead, seed) {
    const car = el('g', { class: 'car' }, parent);
    const skin = (i) => RIDER_SKIN[(seed + i) % RIDER_SKIN.length];
    const hair = (i) => RIDER_HAIR[(seed * 3 + i) % RIDER_HAIR.length];
    [-7, 8].forEach((x, i) => {
      el('path', { d: `M${x - 3} -21 L${x - 7} -33 M${x + 3} -21 L${x + 7} -33`, stroke: skin(i), 'stroke-width': 2.6, 'stroke-linecap': 'round' }, car);
      el('circle', { cx: x, cy: -23, r: 4.6, fill: skin(i) }, car);
      el('path', { d: `M${x - 4.6} -24 A4.6 4.6 0 0 1 ${x + 4.6} -24 Z`, fill: hair(i) }, car);
    });
    const body = lead
      ? 'M-20 -18 H12 Q24 -18 25 -9 L26 -4 H-20 Z'
      : 'M-20 -18 H20 V-4 H-20 Z';
    el('path', { d: body, fill: color, stroke: '#fff', 'stroke-width': 2, 'stroke-linejoin': 'round' }, car);
    el('rect', { x: -16, y: -15, width: 30, height: 3, rx: 1.5, fill: '#fff', opacity: .55 }, car);
    el('circle', { cx: -11, cy: -2, r: 3.6, fill: '#1D1340' }, car);
    el('circle', { cx: 11, cy: -2, r: 3.6, fill: '#1D1340' }, car);
    return car;
  }

  function buildTrain(group, colors, seed) {
    return colors.map((color, i) => buildCar(group, color, i === 0, seed + i));
  }

  function placeTrain(track, cars, lead, spacing) {
    cars.forEach((car, i) => {
      let s = lead - i * spacing;
      s = ((s % track.length) + track.length) % track.length;
      const p = track.at(s);
      car.setAttribute('transform', `translate(${p.x} ${p.y}) rotate(${p.angle})`);
    });
  }

  // Draws ties and rails over the source path, which stays as the ride line.
  function dressTrack(path) {
    const d = path.getAttribute('d');
    const parent = path.parentNode;
    el('path', { d, class: 'ties' }, parent);
    el('path', { d, class: 'rail' }, parent);
  }

  // ---------- hero: physics coaster and Ferris wheel ----------
  function hero(svg) {
    const path = svg.querySelector('.ride-line');
    const supports = svg.querySelector('.support-layer');
    const ground = Number(svg.dataset.ground);
    const track = buildTrack(path);
    buildSupports(track, supports, ground, 30);
    dressTrack(path);
    const cars = buildTrain(svg.querySelector('.train-layer'), ['#FF5A7A', '#FFD34E', '#45BFEA', '#7CF29A'], 1);
    const spacing = 44;

    // The chain lift: anywhere on the long climb the train moves at a steady crawl.
    let liftStart = 0;
    let liftEnd = 0;
    for (let i = 1; i < track.count && !liftEnd; i++) {
      const climbing = track.ys[i] < track.ys[i - 1] - .3;
      if (climbing && !liftStart) liftStart = i;
      const crest = liftStart && track.ys[i] > track.ys[i - 1] + .05;
      if (crest) liftEnd = i;
    }
    const topY = Math.min(...track.ys);
    const gravity = 900;
    const crawl = 75;

    const wheel = svg.querySelector('.wheel-spin');
    const gondolas = [...svg.querySelectorAll('.gondola')];
    const hub = { x: Number(wheel.dataset.cx), y: Number(wheel.dataset.cy), r: Number(wheel.dataset.r) };

    const placeWheel = (deg) => {
      wheel.setAttribute('transform', `rotate(${deg} ${hub.x} ${hub.y})`);
      gondolas.forEach((g, i) => {
        const a = (deg + i * 360 / gondolas.length) * Math.PI / 180;
        g.setAttribute('transform', `translate(${hub.x + Math.cos(a) * hub.r} ${hub.y + Math.sin(a) * hub.r})`);
      });
    };

    let lead = liftStart + spacing * 3 + 40;
    let wheelDeg = 0;
    placeTrain(track, cars, lead, spacing);
    placeWheel(0);
    if (reduceMotion) {
      lead = liftEnd + 60;
      placeTrain(track, cars, lead, spacing);
      return;
    }

    let running = false;
    let last = 0;
    const frame = (now) => {
      if (!running) return;
      const dt = Math.min(.05, (now - last) / 1000);
      last = now;
      const middle = ((lead - spacing * 1.5) % track.length + track.length) % track.length;
      const onLift = middle >= liftStart && middle <= liftEnd;
      const drop = track.at(middle).y - topY;
      const speed = onLift ? crawl : Math.sqrt(crawl * crawl + 2 * gravity * Math.max(0, drop));
      lead = (lead + speed * dt) % track.length;
      placeTrain(track, cars, lead, spacing);
      wheelDeg = (wheelDeg + dt * 7) % 360;
      placeWheel(wheelDeg);
      requestAnimationFrame(frame);
    };
    new IntersectionObserver(([entry]) => {
      const wasRunning = running;
      running = entry.isIntersecting;
      if (running && !wasRunning) {
        last = performance.now();
        requestAnimationFrame(frame);
      }
    }).observe(svg);
  }

  // ---------- strips: the car rides as you scroll ----------
  function strip(svg, index) {
    const path = svg.querySelector('.ride-line');
    const track = buildTrack(path);
    buildSupports(track, svg.querySelector('.support-layer'), Number(svg.dataset.ground), 34);
    dressTrack(path);
    const palettes = [['#6C3AE0', '#F0498F', '#FFD34E'], ['#F0498F', '#45BFEA', '#22A447']];
    const cars = buildTrain(svg.querySelector('.train-layer'), palettes[index % palettes.length], 5 + index * 3);
    const spacing = 44;
    const trainLength = spacing * cars.length;

    const update = () => {
      const rect = svg.getBoundingClientRect();
      const view = window.innerHeight;
      const progress = Math.max(0, Math.min(1, (view - rect.top) / (view + rect.height)));
      const lead = trainLength + progress * (track.length - trainLength * 1.2);
      placeTrain(track, cars, lead, spacing);
    };
    update();
    if (!reduceMotion) {
      let queued = false;
      window.addEventListener('scroll', () => {
        if (queued) return;
        queued = true;
        requestAnimationFrame(() => { queued = false; update(); });
      }, { passive: true });
      window.addEventListener('resize', update);
    }
  }

  // ---------- hero sky: twinkling stars ----------
  function stars(container) {
    let seed = 7;
    const rand = () => (seed = (seed * 9301 + 49297) % 233280) / 233280;
    for (let i = 0; i < 18; i++) {
      const star = document.createElement('span');
      star.className = 'star';
      star.style.left = `${rand() * 100}%`;
      star.style.top = `${rand() * 55}%`;
      star.style.setProperty('--size', `${6 + rand() * 10}px`);
      star.style.animationDelay = `${-rand() * 4}s`;
      star.style.animationDuration = `${2.5 + rand() * 3}s`;
      container.appendChild(star);
    }
  }

  document.querySelectorAll('.hero-coaster').forEach(hero);
  document.querySelectorAll('.ride-strip svg').forEach(strip);
  document.querySelectorAll('.sky').forEach(stars);
})();
