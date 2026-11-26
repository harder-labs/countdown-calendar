import { readFileSync } from 'node:fs'
import Ajv2020 from 'ajv/dist/2020.js'
import addFormats from 'ajv-formats'

const read = relative => JSON.parse(readFileSync(new URL(relative, import.meta.url), 'utf8'))
const ajv = new Ajv2020({ allErrors: true })
addFormats(ajv)
const validate = ajv.compile(read('../../content/schemas/season.schema.json'))
if (!validate(read('../../content/examples/demo-season.json'))) {
  console.error(ajv.errorsText(validate.errors, { separator: '\n' }))
  process.exitCode = 1
} else {
  console.log('Public example matches the season schema.')
}
