# Demo navegable en HTML

Genera un solo archivo HTML con capturas reales de todas las paginas de RNX y la misma navegacion
(secciones, pestanas, desplegables y buscador con Ctrl+K).

Desde `src/RnxCleaner`, con un build Debug hecho:

```bash
bin/Debug/net10.0-windows/win-x64/RNX_Cache_Cleaner.exe --snap <carpeta>/x.png demo es "" dark
python ../../tools/demo/build.py <carpeta> Theme/Sheet.xaml "<salida>.html" ../../tools/demo/template.html
```

`--snap demo` recorre las paginas sin cambiar ningun ajuste y deja en `<carpeta>` un PNG por pagina y `demo.json`.
Ojo: las capturas muestran los datos reales del PC donde se generan (cuenta de Drive, red, programas).
