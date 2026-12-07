pipeline {
    agent any
    options {
        skipDefaultCheckout()
        disableConcurrentBuilds()
        timeout(time: 25, unit: 'MINUTES')
    }

    stages {
        stage('Checkout') {
            steps {
                checkout scm
                bat 'git --version'
                bat 'git log -1 --oneline'
            }
        }
        stage('Restore') {
            steps {
                bat 'dotnet --version'
                bat 'dotnet restore FlowerDelivery.sln'
            }
        }
        stage('Build') {
            steps {
                bat 'dotnet build FlowerDelivery.sln -c Release --no-restore'
            }
        }
        stage('Test') {
            steps {
                bat 'powershell -NoProfile -File ci/test.ps1'
            }
            post {
                always {
                    archiveArtifacts artifacts: 'TestResults/*.trx', allowEmptyArchive: true
                }
            }
        }
        stage('Package') {
            steps {
                script {
                    def commit = bat(script: '@git rev-parse --short=12 HEAD', returnStdout: true).trim()
                    env.IMAGE = "flower-delivery-server:${env.BUILD_NUMBER}-${commit}"
                }
                bat 'docker info --format "{{.ServerVersion}} {{.OSType}}"'
                bat 'docker build -t %IMAGE% .'
                bat 'docker image inspect %IMAGE% --format "{{.Id}} {{.RepoTags}}"'
            }
        }
        stage('Deploy') {
            steps {
                bat 'powershell -NoProfile -File ci/deploy.ps1 %IMAGE%'
            }
        }
    }
}
