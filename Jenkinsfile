pipeline {
    agent { label 'linux && node22 && dotnet10' }

    options {
        timestamps()
        disableConcurrentBuilds()
    }

    parameters {
        string(name: 'RELEASE_BRANCH', defaultValue: 'main', description: 'Branch to receive the next Version.txt patch increment')
    }

    environment {
        DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        DOTNET_NOLOGO = '1'
    }

    stages {
        stage('Read release version') {
            steps {
                script {
                    env.RELEASE_VERSION = readFile('Version.txt').trim()
                    echo "Building Beyblade Tournament Manager ${env.RELEASE_VERSION}"
                }
            }
        }

        stage('Install client dependencies') {
            steps {
                dir('client') {
                    sh 'npm ci'
                }
            }
        }

        stage('Build server and generate socket contracts') {
            steps {
                sh 'dotnet build server/BeybladeTournamentServer/BeybladeTournamentServer.csproj --configuration Release'
            }
        }

        stage('Build Angular client') {
            steps {
                dir('client') {
                    sh 'npm run build -- --configuration production'
                }
            }
        }

        stage('Test') {
            parallel {
                stage('Server tests') {
                    steps {
                        sh 'dotnet test server/BeybladeTournamentServer.Tests -p:SkipTypeGen=true --output "$WORKSPACE_TMP/server-tests"'
                    }
                }
                stage('Client tests') {
                    steps {
                        dir('client') {
                            sh 'npm test -- --watch=false'
                        }
                    }
                }
            }
        }

        stage('Tournament rehearsal') {
            steps {
                sh 'npm run server:build'
                sh 'npm run rehearse'
            }
        }

        stage('Publish six platform builds') {
            steps {
                sh '''
                    set -eu
                    rm -rf dist/releases dist/publish dist/package
                    mkdir -p dist/releases dist/publish dist/package

                    for rid in win-x64 win-arm64 linux-x64 linux-arm64 osx-x64 osx-arm64; do
                      echo "Publishing ${rid}"
                      dotnet publish server/BeybladeTournamentServer/BeybladeTournamentServer.csproj \
                        --configuration Release \
                        --runtime "$rid" \
                        --self-contained true \
                        -p:SkipTypeGen=true \
                        -p:PublishSingleFile=true \
                        -p:IncludeNativeLibrariesForSelfExtract=true \
                        -p:EnableCompressionInSingleFile=true \
                        --output "dist/publish/$rid"

                      mkdir -p "dist/package/$rid"
                      cp -a "dist/publish/$rid/." "dist/package/$rid/"
                      if [ "$rid" = win-x64 ] || [ "$rid" = win-arm64 ]; then
                        (cd "dist/package/$rid" && zip -qr "../../releases/BeybladeTournamentManager-${RELEASE_VERSION}-${rid}.zip" .)
                      else
                        tar -czf "dist/releases/BeybladeTournamentManager-${RELEASE_VERSION}-${rid}.tar.gz" -C "dist/package/$rid" .
                      fi
                    done
                '''
            }
        }

        stage('Persist version tag') {
            steps {
                withCredentials([usernamePassword(
                    credentialsId: 'github-write-token',
                    usernameVariable: 'GIT_USERNAME',
                    passwordVariable: 'GIT_TOKEN'
                )]) {
                    sh '''
                        set -eu
                        git config user.name "Jenkins Release Bot"
                        git config user.email "jenkins-release-bot@users.noreply.github.com"
                        git tag -a "v${RELEASE_VERSION}" -m "Beyblade Tournament Manager ${RELEASE_VERSION}"
                        NEXT_VERSION=$(node scripts/bump-version.mjs)
                        git add Version.txt client/package-lock.json
                        git commit -m "chore: prepare next patch ${NEXT_VERSION} [skip ci]"
                        AUTH=$(printf '%s:%s' "$GIT_USERNAME" "$GIT_TOKEN" | base64 | tr -d '\n')
                        git -c "http.extraheader=AUTHORIZATION: basic $AUTH" push origin HEAD:${RELEASE_BRANCH}
                        git -c "http.extraheader=AUTHORIZATION: basic $AUTH" push origin "v${RELEASE_VERSION}"
                    '''
                }
            }
        }
    }

    post {
        always {
            archiveArtifacts artifacts: 'dist/releases/*', fingerprint: true, allowEmptyArchive: true
        }
        success {
            echo "Release ${env.RELEASE_VERSION} built. Upload the archived platform packages to the matching GitHub Release."
        }
    }
}
