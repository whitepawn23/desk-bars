# Commits de GitHub

Muestra el último commit de la rama predeterminada de un repositorio público. El detalle incluye el repositorio, el identificador abreviado, el autor y la fecha. Haz clic en la ficha para abrir el commit en GitHub.

En la **Biblioteca de widgets**, abre el engranaje de **Commits de GitHub**. En **Repositorio público** puedes ingresar `propietario/repositorio` o la URL de GitHub. La configuración inicial consulta `microsoft/vscode` cada 2 minutos. Ajusta el intervalo en **Actualizar cada**.

La primera lectura establece la referencia de actividad. Un commit distinto puede generar un aviso. Cuando GitHub limita las solicitudes, el widget espera hasta que pueda volver a consultar. Si la consulta falla y hay un commit anterior conocido para ese repositorio, conserva su información y avisa en el detalle.

**Identificador** `github-actions` · [Código fuente](../../GitHubActions.cs)
