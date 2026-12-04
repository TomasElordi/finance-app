# infra

Recursos de AWS que no maneja el stack de la app (`api/template.yaml`) y se crean una sola vez, a mano.

## `github-deploy-roles.yaml`

Roles que usa el workflow de deploy (`.github/workflows/deploy.yml`) a través de GitHub OIDC, sin claves de AWS de larga duración:

- `GitHubDeployRole`: lo asume el workflow, y solo desde la rama `main` de este repo. Puede crear y ejecutar changesets del stack `finance-app`, usar el bucket de SAM y escribir los secretos de la app en SSM (`/finance-app/*`). No puede crear ni modificar IAM, Lambda ni API Gateway por su cuenta.
- `CloudFormationExecRole`: el rol con el que CloudFormation aplica el stack (`sam deploy --role-arn`). Solo puede tocar recursos con el prefijo `finance-app-`.

### Instalación

Con credenciales de administrador (en tu máquina, no en CI):

```bash
# ¿Ya existe el proveedor OIDC de GitHub en la cuenta? Si aparece, usá CreateOidcProvider=false.
aws iam list-open-id-connect-providers

aws cloudformation deploy \
  --region us-east-1 \
  --stack-name finance-app-github-deploy \
  --template-file infra/github-deploy-roles.yaml \
  --capabilities CAPABILITY_NAMED_IAM \
  --parameter-overrides CreateOidcProvider=true

aws cloudformation describe-stacks --region us-east-1 --stack-name finance-app-github-deploy \
  --query "Stacks[0].Outputs" --output table
```

Copiá las dos salidas a secrets del repo (Settings → Secrets and variables → Actions):

| Salida | Secret |
| --- | --- |
| `DeployRoleArn` | `AWS_DEPLOY_ROLE_ARN` |
| `CloudFormationExecRoleArn` | `AWS_CFN_EXEC_ROLE_ARN` |

Para cambiar permisos más adelante, editá la plantilla y volvé a correr el mismo `aws cloudformation deploy`.
