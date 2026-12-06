[mysync](../README.md) › [Contents](../README.md#contents) › Configure

# Configure

Environment variables only: no config file, no prompts.

> [!TIP]
> No storage yet? [azure.md](azure.md) and [aws.md](aws.md) create it from scratch and end with the exact variables to set.

`MYSYNC_PROVIDER` picks the storage: `azure-blob` (the default) or `s3`. It decides which settings mysync reads and requires; the other provider's variables are ignored, so a machine can keep both sets in its environment and switch with `MYSYNC_PROVIDER` alone.

| Variable | Required | Default | Meaning |
| --- | --- | --- | --- |
| `MYSYNC_PROVIDER` | no | `azure-blob` | `azure-blob` or `s3`. |
| `MYSYNC_PARALLELISM` | no | `min(cores × 2, 16)` | Concurrent transfers, 1–64. `--parallel <n>` overrides it for one run. |
| `MYSYNC_COMPRESSION_LEVEL` | no | `fastest` | For shares with [compression](compression.md) on: `fastest` or `optimal` (smaller, slower). |

**Azure Blob Storage** (`MYSYNC_PROVIDER` unset or `azure-blob`):

| Variable | Required | Default | Meaning |
| --- | --- | --- | --- |
| `AZURE_STORAGE_CONNECTION_STRING` | yes | | The storage account. |
| `MYSYNC_CONTAINER` | no | `mysync` | Blob container (3–63 lowercase letters, digits and hyphens). Created when the first share is. Azure only. |
| `MYSYNC_PUBLISH_CONNECTION_STRING` | for publishing | | The storage account publications go to. Its static website must be on. See [Publishing](publishing.md). |
| `MYSYNC_PUBLISH_BASE_URL` | for publishing | | That account's static website address, `https://<account>.z13.web.core.windows.net` (or your own domain). |

**AWS S3** (`MYSYNC_PROVIDER=s3`; see [Using AWS S3](#using-aws-s3)):

| Variable | Required | Default | Meaning |
| --- | --- | --- | --- |
| `MYSYNC_S3_BUCKET` | yes | | The bucket for shares (it must exist; mysync never creates one). |
| `MYSYNC_S3_REGION` | yes, or `AWS_REGION` | `AWS_REGION` | The bucket's region, e.g. `eu-west-1`. |
| `AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY`, `AWS_PROFILE`, … | yes, one way or another | | Credentials, the standard AWS way (below). |
| `MYSYNC_PUBLISH_S3_BUCKET` | for publishing | | The public bucket publications go to. See [Publishing on AWS S3](publishing.md#publishing-on-aws-s3). |
| `MYSYNC_PUBLISH_S3_REGION` | no | the share's region | Its region. |
| `MYSYNC_PUBLISH_AWS_PROFILE` | no | the share's credentials | A credential profile for publishing only. |
| `MYSYNC_PUBLISH_BASE_URL` | for publishing | | Its HTTPS address, `https://<bucket>.s3.<region>.amazonaws.com`, or CloudFront in front of it. |

`MYSYNC_PUBLISH_PROVIDER` (default: `MYSYNC_PROVIDER`) sends publications to the other provider, e.g. Azure shares published to an S3 bucket. Files are then copied through your machine, since neither provider can read the other's objects directly.

```bash
# macOS / Linux (e.g. in ~/.zshrc or ~/.bashrc)
export AZURE_STORAGE_CONNECTION_STRING="DefaultEndpointsProtocol=https;AccountName=...;AccountKey=...;EndpointSuffix=core.windows.net"
```

```powershell
# Windows PowerShell, this session only
$env:AZURE_STORAGE_CONNECTION_STRING = "DefaultEndpointsProtocol=https;AccountName=...;AccountKey=..."
```

The connection string is a secret. Anyone who has it can read and change every share in the account. mysync never prints, logs or stores it, including in `--verbose` output, `--json` output and `.mysynctool`. Keep it out of scripts you commit. The same goes for AWS keys and session tokens.

## Using AWS S3

[aws.md](aws.md) creates the buckets and an IAM user with exactly the permissions mysync needs. Then:

```bash
export MYSYNC_PROVIDER=s3
export MYSYNC_S3_BUCKET=team-shares
export MYSYNC_S3_REGION=eu-west-1
# and credentials, any of the ways below
```

- **Credentials come from the standard AWS chain**, as for the `aws` CLI, and mysync never asks for them or stores them. In order: `AWS_ACCESS_KEY_ID` / `AWS_SECRET_ACCESS_KEY` (with `AWS_SESSION_TOKEN` for temporary keys); the profile `AWS_PROFILE` names (or `default`) in `~/.aws/config` and `~/.aws/credentials`, including **SSO** profiles (run `aws sso login` first) and assumed-role profiles; web identity (`AWS_WEB_IDENTITY_TOKEN_FILE`); the ECS task role; the **EC2 instance role**. On an EC2 server, attach a role with the policy from the guide and set no keys at all.
- **Off EC2, with no credentials anywhere,** mysync looks at the instance metadata endpoint last, which fails within about a second. Set `AWS_EC2_METADATA_DISABLED=true` to skip it.
- **The bucket must exist** and be in `MYSYNC_S3_REGION`. mysync never creates or configures buckets. The first `init` checks the bucket's region.
- **The layout is the same as on Azure:** `shares/<id>/…` and `aliases/<name>` in the bucket. `MYSYNC_CONTAINER` is Azure-only.
- **Leave versioning off** on the shares bucket, so `mysync delete` removes data for good. With versioning on, old versions stay until a lifecycle rule or you remove them, and `delete` warns how many are left.
- **Upload size:** files up to 5 TiB (S3's object limit). Compressed uploads, whose length isn't known until they end, go up to about 4.8 TiB. Beyond that the upload fails with a clear error and nothing is stored. Each upload holds one part (16 MiB, more for very large files) in memory.
- **S3-compatible services aren't supported.** mysync relies on AWS S3's conditional writes and error codes, and is tested only against AWS. Cloudflare R2, MinIO, Wasabi and the like may behave differently in ways that lose data, so there's no endpoint setting.
- **A folder belongs to its storage.** `.mysynctool` records the provider, region and bucket. A folder created on Azure is refused under `MYSYNC_PROVIDER=s3`, and the reverse, before anything is changed.

**If something's wrong on S3:**

| Message | What it means |
| --- | --- |
| `No credentials for AWS S3 were found` (exit 2) | None of the credential sources above has any. |
| `The AWS session has expired … run aws sso login` (exit 8) | An SSO or temporary session ran out. mysync never runs `aws sso login` itself. |
| `The storage rejected the request … access denied` (exit 8) | The IAM policy is missing a permission (the guide lists them). If the identity lacks `s3:ListBucket`, S3 reports a missing object as access denied too, so a share or file that doesn't exist looks like a permission problem. |
| `The bucket … is in us-west-2, not eu-west-1` (exit 2) | Set `MYSYNC_S3_REGION` to the bucket's region. |
| `… doesn't exist in eu-west-1` (exit 2) | Check `MYSYNC_S3_BUCKET` and the region. |
| `this machine's clock is off by about N minute(s)` (exit 2) | S3 refuses requests from a clock more than 15 minutes off. Turn on time sync (NTP). |
| `doesn't serve files to anonymous readers` (`publish`, exit 2) | See [Publishing on AWS S3](publishing.md#publishing-on-aws-s3): usually Block Public Access, often the **account-level** setting. |

---

← [Updating](updating.md) · [Contents](../README.md#contents) · [Quick start](quick-start.md) →
