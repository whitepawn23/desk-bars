# Arquitectura de Desk Bars

Desk Bars se ejecuta como una sola instancia por sesión de Windows. WPF dibuja las barras, las acciones y las notificaciones nativas. El panel de configuración usa WebView2 para mostrar los archivos que se distribuyen con la aplicación.

## Componentes

| Componente | Responsabilidad |
| --- | --- |
| [Inicio de la aplicación](../App.xaml.cs) | Aplica el bloqueo de instancia por sesión. Los recursos y la ventana inicial se declaran en [App.xaml](../App.xaml). |
| [Panel](../Dashboard/MainWindow.xaml.cs) | Gestiona el ciclo de vida de las barras, el catálogo, las lecturas, el guardado y el área de notificación. [EditorCommands.cs](../Dashboard/EditorCommands.cs) valida y ejecuta los comandos del panel. |
| [Interfaz web](../Ui/index.html) | Presenta la navegación y la configuración. [desk-bars.js](../Ui/desk-bars.js) representa el estado que envía el anfitrión y emite los comandos. [widget-controls.js](../Ui/widget-controls.js) y [dashboard-dialogs.js](../Ui/dashboard-dialogs.js) implementan los controles y formularios compartidos. |
| [Modelo de barra](../Bars/BarDefinition.cs) | Define la posición, la escala general, el alto, la apariencia y las asignaciones. La configuración de cada widget puede incluir sus propias dimensiones. |
| [Ventana de barra](../Bars/BarWindow.xaml.cs) | Dibuja la superficie y aplica el tamaño y la posición. [BarWindow.Presentation.cs](../Bars/BarWindow.Presentation.cs) actualiza las fichas. [WidgetPanelComposer.cs](../Bars/WidgetPanelComposer.cs) compone sus regiones y [WidgetViewport.cs](../Bars/WidgetViewport.cs) ajusta la tira al espacio disponible. |
| [Integración con Windows](../Platform/ScreenPlacement.cs) | Resuelve monitores, áreas de trabajo y reservas de borde. [PanelTrayIcon.cs](../Platform/PanelTrayIcon.cs) gestiona el ícono del área de notificación y [WindowsStartup.cs](../Platform/WindowsStartup.cs) registra el inicio de sesión del usuario. |
| [Catálogo de widgets](../WidgetRuntime/WidgetCatalog.cs) | Detecta los archivos instalados, actualiza el catálogo y gestiona las instancias. [WidgetFactory.cs](../WidgetRuntime/WidgetFactory.cs) valida los metadatos y carga los complementos. |
| [Configuración](../Configuration/SettingsStore.cs) | Persiste los datos del usuario. [WidgetConfiguration.cs](../Configuration/WidgetConfiguration.cs) valida y convierte los campos antes de entregarlos al proveedor. |
| [SDK](../WidgetSdk/IDeskBarsWidget.cs) | Define los contratos de configuración, lectura, [presentación](../WidgetSdk/WidgetPresentation.cs), [acciones](../WidgetSdk/WidgetAction.cs) y [notificaciones](../WidgetSdk/WidgetReading.cs). |

## Panel y ventanas

[EditorBridge.cs](../Dashboard/EditorBridge.cs) asigna el origen virtual `https://desk-bars.invalid` a los archivos de `Ui/`. El panel usa recursos locales y se comunica con el anfitrión mediante mensajes JSON. El anfitrión valida el origen, la forma y el tamaño de los mensajes. Los formularios con respuestas asíncronas usan identificadores de solicitud para asociar cada respuesta con su control.

La escala general se aplica a toda la superficie de la barra, incluido el fondo, el borde y sus fichas. El ajuste de altura y los anchos se calculan en unidades independientes del dispositivo. La ventana convierte las dimensiones a píxeles físicos al posicionarse en el monitor. Si la tira supera el ancho disponible, la barra ajusta primero los anchos automáticos y después los explícitos. La tira se reduce para encajar si sigue superando el espacio disponible. Consulta [BarWindow.Width.cs](../Bars/BarWindow.Width.cs).

El panel coordina las ventanas y aplica los cambios visuales en el hilo de interfaz. Cerrar el panel lo oculta cuando el área de notificación está disponible. **Salir** detiene la actualización de datos, guarda el estado y cierra las barras.

## Lecturas, acciones y notificaciones

- El catálogo explora la carpeta `Widgets` del ejecutable. Si una edición del código falla al compilar, puede mantener el complemento que ya funciona y mostrar el error en la biblioteca.
- Los widgets de lectura automática tienen como máximo una lectura en curso por instancia. Las lecturas se ejecutan fuera del hilo de interfaz. El anfitrión descarta los resultados que ya no corresponden a la configuración activa.
- Una lectura compartida se puede mostrar en varias barras. Los widgets con `SettingsPerBar` usan una instancia por asignación configurada. Los widgets de acción se ejecutan a partir de la interacción del usuario.
- El anfitrión representa la carga en la región de lectura de la ficha. Puede mostrar el progreso a partir de los ámbitos de solicitud declarados por el proveedor o del tiempo de espera de una lectura automática.
- El [anfitrión de notificaciones](../Bars/WidgetNotificationHost.cs) presenta avisos junto a una ficha visible. Una lectura por instancia conserva su ficha de origen. Si todavía no hay una ficha disponible, el aviso queda pendiente.

## Archivos de ejecución

| Ubicación | Contenido |
| --- | --- |
| `%LOCALAPPDATA%\DeskBars\bars.json` | Disposición de las barras, asignaciones, preferencias de la biblioteca y estado de actividad. |
| `%LOCALAPPDATA%\DeskBars\Editor\` | Perfil de WebView2, con el almacenamiento local de las interfaces integradas. |
| `Ui/` junto al ejecutable | Páginas, scripts, estilos y recursos del panel. |
| `Widgets/` junto al ejecutable | Complementos y sus recursos. |
| `WidgetCompiler/` junto al ejecutable | Referencias que usa Roslyn para compilar el código C# cargado por la biblioteca. |
| `bin/`, `obj/` y `dist/` | Salidas locales de compilación o publicación. |

Consulta la [guía de desarrollo](development.md) para compilar y verificar cambios y la [guía de la biblioteca](widgets.md) para administrar complementos.
