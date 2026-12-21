/*
 *   _____                                ______
 *  /_   /  ____  ____  ____  _________  / __/ /_
 *    / /  / __ \/ __ \/ __ \/ ___/ __ \/ /_/ __/
 *   / /__/ /_/ / / / / /_/ /\_ \/ /_/ / __/ /_
 *  /____/\____/_/ /_/\__  /____/\____/_/  \__/
 *                   /____/
 *
 * Authors:
 *   Zongsoft Studio
 *
 * Copyright (c) Zongsoft Studio. All rights reserved.
 *
 * Licensed under the MIT License (see LICENSE).
 */

// Start only disposable loopback databases. No host volume, shared server or external connection string.
import { spawnSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { setTimeout as delay } from 'node:timers/promises'
import { connect } from 'node:net'
import assert from 'node:assert/strict'
import { existsSync } from 'node:fs'

const program = process.argv[2]
assert(program && existsSync(program), 'Pass the path to the isolated RepositoryChecks.dll')
function podman(...args) {
	const result = spawnSync('podman', args, { windowsHide: true, timeout: 60000, encoding: 'utf8' })
	if(result.error || result.status) throw result.error ?? Error(result.stderr)
	return result.stdout.trim()
}

function reachable(port) {
	return new Promise(resolve => {
		const socket = connect({ host: '127.0.0.1', port })
		const finish = ok => { socket.destroy(); resolve(ok) }
		socket.setTimeout(1500, () => finish(false))
		socket.on('error', () => finish(false))
		socket.on('connect', () => finish(true))
	})
}

async function run(dialect) {
	const mysql = dialect === 'mysql', dbPort = mysql ? 3306 : 5432
	const image = 'docker.io/library/' + (mysql ? 'mysql:8.4.11' : 'postgres:18.6')
	const password = randomUUID()
	const id = podman('run', '-d', '--rm', '--pull=never', '--name', 'report-review-' + randomUUID(),
		'-p', '127.0.0.1::' + dbPort,
		'-e', (mysql ? 'MYSQL_DATABASE=' : 'POSTGRES_DB=') + 'catalog',
		'-e', (mysql ? 'MYSQL_USER=' : 'POSTGRES_USER=') + 'review',
		'-e', (mysql ? 'MYSQL_PASSWORD=' : 'POSTGRES_PASSWORD=') + password,
		...(mysql ? ['-e', 'MYSQL_ROOT_PASSWORD=' + randomUUID()] : []), image)
	assert.match(id, /^[0-9a-f]{64}$/)
	try {
		const address = podman('port', id, dbPort + '/tcp')
		assert.match(address, /^127\.0\.0\.1:\d+$/)
		const port = address.split(':')[1]
		let ready = false
		for(let n = 0; n < 90; n++) {
			if(podman('exec', id, 'cat', '/proc/1/comm') === (mysql ? 'mysqld' : 'postgres')) {
				try {
					const result = mysql
						? podman('exec', '-e', 'MYSQL_PWD=' + password, id, 'mysql', '-h127.0.0.1', '-ureview', '-BN', '-e', 'SELECT 1', 'catalog')
						: podman('exec', id, 'psql', '-qAt', '-U', 'review', '-d', 'catalog', '-c', 'SELECT 1')
					if(result === '1' && await reachable(port)) { ready = true; break }
				} catch {}
			}
			await delay(700)
		}
		assert(ready, dialect + ' listener unavailable')
		const result = spawnSync('dotnet', [program, dialect], {
			windowsHide: true, timeout: 100000, encoding: 'utf8',
			env: { ...process.env, REPORTING_REVIEW_PORT: port, REPORTING_REVIEW_PASSWORD: password },
		})
		for(const output of [result.stdout, result.stderr]) if(output) console.log(output.replaceAll(password, '***').trim())
		if(result.error || result.status) throw result.error ?? Error(dialect + ' verification failed')
	} finally { podman('stop', '-t', '10', id) }
}

for(const dialect of ['mysql', 'postgres']) {
	if(process.argv[3] && process.argv[3] !== dialect) continue
	try { await run(dialect) }
	catch(error) { console.error(error.message); process.exitCode = 1 }
}
