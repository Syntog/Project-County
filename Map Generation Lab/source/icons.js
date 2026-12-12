const paths = {
  soil:'M12 21v-7C12 7 17 4 22 4c0 5-3 10-10 10ZM12 17C5 17 2 13 2 8c5 0 10 3 10 9ZM7 21h10',
  county:'M3 5l6-2 6 2 6-2v16l-6 2-6-2-6 2ZM9 3v3m0 3v3m0 3v4m6-14v4m0 3v3m0 3v3',
  compare:'M4 4h16v16H4zM12 2v20M7 8v8m10-8v8',
  bookmark:'M6 4q0-1 1-1h10q1 0 1 1v17l-6-4-6 4z',
  download:'M12 3v12m-5-5 5 5 5-5M4 15v5h16v-5',
  down:'M6 9l6 6 6-6',
  image:'M4 3h16q1 0 1 1v16q0 1-1 1H4q-1 0-1-1V4q0-1 1-1M3 17l5-5 4 4 5-6 4 5M9 8a1.5 1.5 0 1 1-3 0 1.5 1.5 0 1 1 3 0',
  mountain:'M2 19 9 5l4 8 3-5 6 11ZM6 13l3-2 3 2',
  grid:'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
  file:'M5 3h9l5 5v13H5ZM14 3v6h5M9 13h6m-6 4h6',
  info:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M12 16v-5m0-3v-.1',
  copy:'M9 9h12v12H9zM15 6V3H3v12h3',
  enter:'M20 5v10H4m5-5-5 5 5 5',
  shuffle:'M3 6h2q3 0 5 4m4 5q2 3 4 3h3M3 18h2c7 0 7-12 13-12h3m-3-3 3 3-3 3m0 6 3 3-3 3',
  reset:'M4 10a8 8 0 1 1 1 7M4 4v6h6',
  rivers:'M8 3c7 4-7 5 4 9s-3 6-5 9M13 3c7 4-7 5 4 9s-2 7-4 9M3 8h2m12 0h4M3 15h5',
  lakes:'M3 11l4-6 5 6 4-8 5 8M2 14q2 2 5 0t5 0 5 0 5 0M6 19q2 1.5 4 0t4 0 4 0',
  hills:'M2 18q4-16 13 0M10 11q7-14 12 7M2 18h20',
  ocean:'M2 7q2 2 5 0t5 0 5 0 5 0M2 12q2 2 5 0t5 0 5 0 5 0M2 17q2 2 5 0t5 0 5 0 5 0',
  ruler:'M3 15 15 3l6 6L9 21ZM7 12l2 2m1-5 2 2m1-5 2 2',
  pine:'M11 3 5 11h3l-5 7h16l-5-7h3ZM11 18v3M17 6l4 6h-2l3 5',
  contour:'M4 10q1-8 8-7c6 1 4 5 8 8q4 7-3 9-7 1-12-2-4-2-1-8ZM8 10q1-5 5-2l3 5q2 4-4 3-6 0-4-6ZM12 11v1',
  label:'M3 5h18M5 5v3m14-3v3M12 5v14m-4 0h8',
  plus:'M5 12h14M12 5v14', minus:'M5 12h14',
  fit:'M3 9V3h6m6 0h6v6m0 6v6h-6m-6 0H3v-6',
  grip:'M8 7l-5 5 5 5m8-10 5 5-5 5',close:'M5 5l14 14M5 19 19 5'
};
function icon(key) {
  return '<svg class="icon" aria-hidden="true" viewBox="0 0 24 24"><path d="'+paths[key]+'"/></svg>';
}
document.querySelectorAll('[data-icon]').forEach(el => el.outerHTML = icon(el.dataset.icon));
