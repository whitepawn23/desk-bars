# Desk Bars

Desk Bars agrega barras personalizables al escritorio de Windows. Cada barra tiene sus propios widgets, posición, tamaño y apariencia. Puedes mantener varias barras a la vista y administrarlas desde un solo panel.

## Instalación

1. Abre la [página de descarga en GitHub](https://github.com/whitepawn23/desk-bars/releases/latest) y descarga el archivo ZIP para Windows x64.
2. Extrae el contenido completo en una carpeta donde tengas permiso de escritura, como `%LOCALAPPDATA%\Programs\DeskBars`.
3. Ejecuta `DesktopBars.exe` desde esa carpeta. El paquete incluye el entorno de ejecución de .NET.
4. Si el panel indica que falta WebView2, instala el [entorno de ejecución Evergreen de Microsoft Edge WebView2](https://developer.microsoft.com/es-es/microsoft-edge/webview2/#download-section) y vuelve a abrir Desk Bars.

Para usar exactamente los controles que describe esta guía, ejecuta el paquete generado desde el código de este repositorio. [Guía de compilación](docs/development.md#compilar-y-ejecutar)

## Crear y configurar una barra

1. En **Tus barras**, pulsa **Agregar barra** (+). Selecciona la barra y haz clic en su nombre si quieres cambiarlo. Confirma el nombre con **Enter**.
2. Abre **Widgets** para buscar y agregar elementos. Usa **Reordenar en la barra** para cambiar su orden. Si falta algún elemento, revisa si está activo en la **Biblioteca de widgets**.
3. Abre **Disposición** para configurar la barra.

| Sección | Controles |
| --- | --- |
| **Posición y tamaño** | Usa una barra flotante o fíjala al borde izquierdo o derecho de un monitor. En una barra flotante puedes bloquear la posición o permitir que se superponga a la barra de tareas. Ajusta el alto y cambia la escala de toda la barra entre 50 % y 150 %. Pulsa el valor de escala para restablecerlo al 100 %. |
| **Vista de los widgets** | Elige la vista **Detallada** o **Compacta** y activa los separadores si los necesitas. |
| **Apariencia** | Activa el fondo o el borde, elige sus colores y ajusta las esquinas. La opacidad se aplica al fondo cuando está visible. |

Para mover una barra flotante, arrastra su agarradera. Haz doble clic en la agarradera para volver a la configuración de esa barra. **Ocultar barra** conserva sus ajustes y asignaciones para cuando uses **Mostrar barra**. **Quitar barra** elimina esa configuración después de confirmar.

## Panel e inicio con Windows

Cerrar el panel deja las barras funcionando. Para volver al panel, usa el ícono de Desk Bars en el área de notificación de Windows. Para cerrar el programa y sus barras, usa **Salir** desde el panel o desde el menú del ícono.

Para restaurar las barras al iniciar sesión, abre **Configuración de Desk Bars** con el engranaje junto al nombre de la aplicación y activa **Iniciar con Windows**. Al iniciar de esta forma, el panel queda en el área de notificación.

## Archivos y copias de respaldo

Desk Bars guarda la configuración del usuario en `%LOCALAPPDATA%\DeskBars`. El archivo `bars.json` contiene la disposición y las asignaciones de las barras, junto con la configuración de la biblioteca. Los archivos de widgets instalados manualmente y sus recursos se guardan en la carpeta `Widgets` junto al ejecutable.

Antes de trasladar o reemplazar la carpeta de la aplicación, cierra Desk Bars con **Salir** y conserva una copia de tus archivos personalizados en `Widgets`. Para respaldar la configuración y los datos locales, copia también `%LOCALAPPDATA%\DeskBars`.

## Más documentación

- [Usar la biblioteca de widgets](docs/widgets.md)
- [Compilar Desk Bars y desarrollar extensiones](docs/development.md)
- [Consultar la arquitectura de la aplicación](docs/architecture.md)

Desk Bars se distribuye bajo la [licencia Apache](LICENSE).
