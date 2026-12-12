const language = navigator.language.toLowerCase().startsWith('de') ? 'de' : 'en';
location.replace(`./${language}/`);
